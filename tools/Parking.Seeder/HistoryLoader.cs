using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.Simulator.Generation;
using Parking.Simulator.Profiles;

namespace Parking.Seeder;

/// <summary>
/// Streams a catalogue's history into the event store, as already received and projected
/// (<c>receivedAt = occurredAt</c>). It must run before the first aggregation: the aggregation reads
/// new events by <c>receivedAt</c> after its watermark and would never see these. The state is checked
/// before and after the load; a run still computing at the end is not seen, so stop the workers.
/// </summary>
internal sealed class HistoryLoader(
    ITopologySource topology, IOccupancySummaryStore summaries, IOccupancyHistoryImport import, TimeProvider clock)
{
    private const int BatchSize = 5000;

    public async Task<HistoryManifest> LoadAsync(
        CatalogueManifest catalogue, HistoryOptions options, Action<int> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Days);
        if (await summaries.GetStateAsync(cancellationToken) is not null)
        {
            throw new SeedingRefusedException(
                "The occupancy was already aggregated, so a history loaded now would never be aggregated; reset the environment first.");
        }

        var known = (await topology.LoadAllAsync(cancellationToken)).Select(slot => slot.SlotId).ToHashSet();
        if (!catalogue.Slots.All(slot => known.Contains(slot.SlotId)))
        {
            throw new SeedingRefusedException("The catalogue manifest is not of this database.");
        }

        var started = clock.GetTimestamp();
        var end = options.End.ToUniversalTime();
        var start = end.AddDays(-options.Days);
        // The profiles' curves are per UTC hour, so they start at midnight; earlier reports are skipped.
        var midnight = new DateTimeOffset(start.UtcDateTime.Date, TimeSpan.Zero);
        var profile = DemandProfiles.Generate(new ProfileOptions(options.Seed, midnight, options.Days + 1, catalogue.Zones));
        var slots = catalogue.Slots
            .Select(slot => new ProfiledSlot(new SimulatedSlot(slot.SlotId, slot.SensorId), slot.Zone))
            .ToList();
        var positions = catalogue.Slots.Select((slot, position) => (slot.SlotId, position))
            .ToDictionary(entry => entry.SlotId, entry => entry.position);
        var reports = new ReportOptions(options.Seed, options.ReportInterval, Duration: end - midnight);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var batch = new List<OccupancyEvent>(BatchSize);
        var latest = new (DateTimeOffset At, bool Occupied)[slots.Count];
        var count = 0;
        foreach (var report in ProfiledHistory.Events(profile, slots, reports))
        {
            if (report.OccurredAt < start)
            {
                continue;
            }

            var position = positions[report.SlotId];
            var slot = catalogue.Slots[position];
            if (report.OccurredAt >= latest[position].At)
            {
                latest[position] = (report.OccurredAt, report.Type == OccupancyEventTypes.Occupied);
            }

            hash.AppendData(Encoding.ASCII.GetBytes(string.Create(
                CultureInfo.InvariantCulture,
                $"{report.EventId}|{position}|{report.Type}|{report.OccurredAt.ToUnixTimeMilliseconds()}\n")));
            batch.Add(new OccupancyEvent(
                report.EventId, report.SensorId, report.SlotId, slot.ParkId, slot.ZoneId, report.Type,
                report.OccurredAt, report.OccurredAt, report.SensorType, null));
            if (batch.Count == BatchSize)
            {
                await import.ImportAsync(batch, cancellationToken);
                count += batch.Count;
                batch.Clear();
                progress(count);
            }
        }

        await import.ImportAsync(batch, cancellationToken);
        count += batch.Count;
        if (await summaries.GetStateAsync(cancellationToken) is not null)
        {
            throw new SeedingRefusedException(
                "The occupancy was aggregated while the history was loading, so part of it may never be aggregated; reset the environment first.");
        }

        return new HistoryManifest(
            options.Seed, options.Days, options.ReportInterval.TotalSeconds, start, end, slots.Count, count,
            Convert.ToHexStringLower(hash.GetHashAndReset()),
            [.. Enumerable.Range(0, latest.Length).Where(position => latest[position].Occupied)],
            Math.Round(clock.GetElapsedTime(started).TotalSeconds, 1));
    }
}
