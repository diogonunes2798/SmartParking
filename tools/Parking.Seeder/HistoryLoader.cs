using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Ingestion;
using Parking.Application.Parks;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Infrastructure.Mongo;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.Seeder;

/// <summary>
/// Loads the generator's history (<see cref="ProfiledHistory"/>) on the catalogue's slots, position
/// by position. The simulated clock has to stand at the window's end, at most a day later
/// (F5-H-CLK): earlier, the last hours would never be aggregated; later, empty hours would be.
/// </summary>
internal sealed class HistoryLoader(
    IServiceProvider services, IServiceScopeFactory scopes, IOccupancyEventImport events, TimeProvider clock)
{
    private static readonly TimeSpan MaxPastWindowEnd = TimeSpan.FromDays(1);

    public async Task<Result<HistorySummary>> RunAsync(HistoryLoadOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Days);

        if (options.WindowEnd.UtcDateTime.TimeOfDay != TimeSpan.Zero)
        {
            return Refuse(SeederErrors.WindowNotAtMidnight, "The window ends at a UTC midnight.");
        }

        var now = clock.GetUtcNow();
        if (now < options.WindowEnd || now > options.WindowEnd + MaxPastWindowEnd)
        {
            return Refuse(SeederErrors.ClockNotAtWindowEnd, "Set Clock:Offset so that now is the end of the window.");
        }

        if (!await events.IsEmptyAsync(cancellationToken))
        {
            return Refuse(SeederErrors.EventsNotEmpty, "The event log already has events.");
        }

        if (await ReadSlotsAsync(options.Catalogue, cancellationToken) is not { } slots)
        {
            return Refuse(SeederErrors.CatalogueMismatch, "The catalogue does not have the shape given.");
        }

        await services.InitializeMongoIndexesAsync(cancellationToken);

        var catalogue = options.Catalogue;
        var profile = DemandProfiles.Generate(new ProfileOptions(
            catalogue.Seed, options.WindowEnd.AddDays(-options.Days), options.Days, catalogue.Zones));
        var profiled = slots.Select((slot, position) => new ProfiledSlot(slot.Slot, position % catalogue.Zones)).ToList();
        var placements = slots.ToDictionary(slot => slot.Slot.SlotId, slot => (slot.ParkId, slot.ZoneId));
        var reports = ProfiledHistory.Events(profile, profiled, new ReportOptions(catalogue.Seed, options.ReportInterval));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var loaded = reports.Select(report =>
        {
            hash.AppendData(Encoding.UTF8.GetBytes(string.Create(
                CultureInfo.InvariantCulture, $"{report.EventId}|{report.OccurredAt.ToUnixTimeMilliseconds()}|{report.Type}\n")));
            var (parkId, zoneId) = placements[report.SlotId];
            return new OccupancyEvent(
                report.EventId, report.SensorId, report.SlotId, parkId, zoneId, report.Type, report.OccurredAt,
                report.OccurredAt, report.SensorType, MetadataJson: null);
        });

        await using var scope = scopes.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ImportOccupancyHistory>().HandleAsync(loaded, cancellationToken);
        return result.IsSuccess
            ? Result.Success(new HistorySummary(result.Value, slots.Count, Convert.ToHexStringLower(hash.GetHashAndReset())))
            : Result.Failure<HistorySummary>(result.Error!);
    }

    /// <summary>The catalogue's slots by position, or null when it does not have the shape given.</summary>
    private async Task<List<(SimulatedSlot Slot, Guid ParkId, Guid ZoneId)>?> ReadSlotsAsync(
        CatalogueOptions shape, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var parks = await scope.ServiceProvider.GetRequiredService<IParkRepository>().ListAsync(cancellationToken);
        var sensors = (await scope.ServiceProvider.GetRequiredService<ITopologySource>().LoadAllAsync(cancellationToken))
            .ToDictionary(placement => placement.SlotId, placement => placement.ActiveSensorId);
        if (parks.Count != shape.Zones * shape.ParksPerZone || sensors.Count != shape.Slots)
        {
            return null;
        }

        var names = (
            from zone in Enumerable.Range(0, shape.Zones)
            from park in Enumerable.Range(0, shape.ParksPerZone)
            select CatalogueLayout.ParkName(zone, park)).ToHashSet(StringComparer.Ordinal);
        var codes = Enumerable.Range(0, shape.SlotsPerPark).Select(CatalogueLayout.SlotCode).ToList();
        var byPosition = new (SimulatedSlot Slot, Guid ParkId, Guid ZoneId)[shape.Slots];
        var repository = scope.ServiceProvider.GetRequiredService<ISlotRepository>();
        foreach (var park in parks)
        {
            if (!names.Remove(park.Name))
            {
                return null;
            }

            var slots = await repository.ListByParkAsync(park.Id, cancellationToken);
            if (!slots.Select(slot => slot.Code).Order(StringComparer.Ordinal).SequenceEqual(codes, StringComparer.Ordinal))
            {
                return null;
            }

            foreach (var slot in slots)
            {
                if (sensors.GetValueOrDefault(slot.Id) is not { } sensorId)
                {
                    return null;
                }

                byPosition[CatalogueLayout.Position(shape.Zones, shape.SlotsPerPark, park.Name, slot.Code)] =
                    (new SimulatedSlot(slot.Id, sensorId), park.Id, park.ZoneId);
            }
        }

        return [.. byPosition];
    }

    private static Result<HistorySummary> Refuse(string code, string detail) =>
        Result.Failure<HistorySummary>(new DomainError(code, detail));
}
