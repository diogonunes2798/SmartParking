using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Ingestion;
using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Users;
using Parking.Simulator.Generation;

namespace Parking.Seeder;

/// <summary>
/// Creates the reference catalogue through the application's use cases, so every entity has its
/// audit entry and outbox message, as if an operator had created it (F5-PLAN): tariffs, parks,
/// slots, sensors, drivers with a vehicle and a payment method, and, last, open sessions. Each use
/// case runs in a scope of its own, like a request. Only into an empty catalogue and event log.
/// </summary>
internal sealed class CatalogueSeeder(IServiceScopeFactory scopes, IOccupancyEventImport events, TimeProvider clock)
{
    private const string SensorModel = "magnetic-v1";
    private const string Firmware = "1.0.0";
    private const int Concurrency = 8;

    /// <summary>A tariff cannot start in the past (F2-TAR2): far enough ahead to still be in the future when checked.</summary>
    private static readonly TimeSpan TariffLead = TimeSpan.FromSeconds(5);

    /// <summary>Beyond the instant any restore of the copy starts at, so the sessions are still running.</summary>
    private static readonly TimeSpan SessionLength = TimeSpan.FromHours(48);

    public async Task<Result<CatalogueSummary>> RunAsync(CatalogueOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Zones);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.ParksPerZone);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.SlotsPerPark);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Drivers);
        ArgumentOutOfRangeException.ThrowIfNegative(options.OpenSessions);
        // One open session per slot and per vehicle.
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.OpenSessions, Math.Min(options.Drivers, options.Slots));

        await using (var scope = scopes.CreateAsyncScope())
        {
            if ((await scope.ServiceProvider.GetRequiredService<IParkRepository>().ListAsync(cancellationToken)).Count > 0)
            {
                return Refuse(SeederErrors.CatalogueNotEmpty, "The catalogue already has parks.");
            }
        }

        if (!await events.IsEmptyAsync(cancellationToken))
        {
            return Refuse(SeederErrors.EventsNotEmpty, "The event log already has events.");
        }

        var zones = CatalogueLayout.ZoneIds(options.Seed, options.Zones);
        var lastValidFrom = DateTimeOffset.MinValue;
        for (var zone = 0; zone < zones.Count; zone++)
        {
            // Read at each tariff: the lead must cover one write, not all the zones before it.
            var validFrom = new DateTimeOffset(clock.GetUtcNow().Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, TimeSpan.Zero) + TariffLead;
            lastValidFrom = validFrom;
            var data = new TariffData(zones[zone], validFrom, ValidTo: null, 1.00m + (0.50m * (zone % 3)), 0.50m, 12.00m);
            await ExecuteAsync<CreateTariff, Domain.Tariffs.Tariff>(useCase => useCase.HandleAsync(data, null, cancellationToken));
        }

        var slotIds = await CreateParksAsync(options, zones, cancellationToken);
        var drivers = await CreateDriversAsync(options, cancellationToken);

        var wait = lastValidFrom - clock.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, clock, cancellationToken);
        }

        await ForEachAsync(options.OpenSessions, async (i, ct) =>
            await ExecuteAsync<OpenSession, Domain.Sessions.ParkingSession>(useCase => useCase.HandleAsync(
                slotIds[i], drivers[i].VehicleId, clock.GetUtcNow() + SessionLength, drivers[i].UserId, ct)), cancellationToken);

        return Result.Success(new CatalogueSummary(
            options.Zones * options.ParksPerZone, options.Slots, options.Drivers, options.OpenSessions));
    }

    /// <returns>The slot ids by position.</returns>
    private async Task<Guid[]> CreateParksAsync(CatalogueOptions options, IReadOnlyList<Guid> zones, CancellationToken cancellationToken)
    {
        // Parks around the centre of Lisbon, for the nearby search.
        var random = new SplitMix64(unchecked((ulong)(long)options.Seed) ^ 0x9A2C_9A2C_9A2C_9A2CUL);
        var operatorId = random.NextGuidV8();
        var slotIds = new Guid[options.Slots];
        for (var park = 0; park < options.ParksPerZone; park++)
        {
            for (var zone = 0; zone < options.Zones; zone++)
            {
                var name = CatalogueLayout.ParkName(zone, park);
                var data = new ParkData(
                    name,
                    38.70 + (random.NextInclusive(80_000) / 1_000_000.0),
                    -9.20 + (random.NextInclusive(100_000) / 1_000_000.0),
                    options.SlotsPerPark,
                    ParkType.Garage,
                    operatorId,
                    zones[zone]);
                var created = await ExecuteAsync<CreatePark, Park>(useCase => useCase.HandleAsync(data, null, cancellationToken));

                await ForEachAsync(options.SlotsPerPark, async (i, ct) =>
                {
                    var code = CatalogueLayout.SlotCode(i);
                    var slot = await ExecuteAsync<CreateSlot, Domain.Slots.ParkingSlot>(useCase => useCase.HandleAsync(
                        new SlotData(created.Id, code, VehicleType.Car, IsActive: true), null, ct));
                    await ExecuteAsync<CreateSensor, Domain.Sensors.Sensor>(useCase => useCase.HandleAsync(
                        slot.Id, SensorModel, Firmware, null, ct));
                    slotIds[CatalogueLayout.Position(options.Zones, options.SlotsPerPark, name, code)] = slot.Id;
                }, cancellationToken);
            }
        }

        return slotIds;
    }

    private async Task<(Guid UserId, Guid VehicleId)[]> CreateDriversAsync(CatalogueOptions options, CancellationToken cancellationToken)
    {
        var drivers = new (Guid UserId, Guid VehicleId)[options.Drivers];
        await ForEachAsync(options.Drivers, async (i, ct) =>
        {
            var (name, email, plate, token) = FictitiousData.Driver(options.Seed, i);
            var user = await ExecuteAsync<RegisterDriver, User>(useCase => useCase.HandleAsync(name, email, null, ct));
            var vehicle = await ExecuteAsync<AddVehicle, Vehicle>(useCase => useCase.HandleAsync(user.Id, VehicleType.Car, plate, null, ct));
            await ExecuteAsync<AddPaymentMethod, PaymentMethod>(useCase => useCase.HandleAsync(user.Id, PaymentMethodType.Card, token, null, ct));
            drivers[i] = (user.Id, vehicle.Id);
        }, cancellationToken);
        return drivers;
    }

    private async Task<T> ExecuteAsync<TUseCase, T>(Func<TUseCase, Task<Result<T>>> run)
        where TUseCase : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        var result = await run(scope.ServiceProvider.GetRequiredService<TUseCase>());

        // Nothing here is expected to fail on an empty catalogue.
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"{typeof(TUseCase).Name} failed with '{result.Error!.Code}'.");
    }

    private static Task ForEachAsync(int count, Func<int, CancellationToken, ValueTask> body, CancellationToken cancellationToken) =>
        Parallel.ForEachAsync(
            Enumerable.Range(0, count),
            new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = cancellationToken },
            body);

    private static Result<CatalogueSummary> Refuse(string code, string detail) =>
        Result.Failure<CatalogueSummary>(new DomainError(code, detail));
}
