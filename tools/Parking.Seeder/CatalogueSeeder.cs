using System.Globalization;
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
using Parking.Domain.Sensors;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;
using Parking.Simulator.Generation;

namespace Parking.Seeder;

/// <summary>
/// Creates the catalogue through the same use cases as the API, one unit of work per command, so
/// every entity has its audit entry and outbox message and the workers project it as usual.
/// </summary>
internal sealed class CatalogueSeeder(IServiceScopeFactory scopes, ITopologySource topology, TimeProvider clock)
{
    private const string SensorModel = "magnetic-v1";
    private static readonly TimeSpan TariffLead = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SessionPlan = TimeSpan.FromHours(2);

    public async Task<CatalogueManifest> SeedAsync(CatalogueOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Zones);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.ParksPerZone);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.SlotsPerPark);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Drivers);
        // One open session per slot and per vehicle.
        ArgumentOutOfRangeException.ThrowIfNegative(options.OpenSessions);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.OpenSessions, Math.Min(options.Drivers, options.Slots));
        if ((await topology.LoadAllAsync(cancellationToken)).Count > 0)
        {
            throw new SeedingRefusedException("The database already has a catalogue; reset the environment first.");
        }

        // Ids that the platform does not assign follow the seed.
        var random = new SplitMix64(unchecked((ulong)(long)options.Seed) ^ 0x5EED_5EED_5EED_5EEDUL);
        var operatorId = random.NextGuidV8();
        var zoneIds = Enumerable.Range(0, options.Zones).Select(_ => random.NextGuidV8()).ToList();

        var tariffsFrom = DateTimeOffset.MinValue;
        var slots = new List<CatalogueSlot>(options.Slots);
        for (var zone = 0; zone < options.Zones; zone++)
        {
            // A tariff cannot start in the past, and the zones before this one take a while.
            tariffsFrom = clock.GetUtcNow() + TariffLead;
            await CreateTariffAsync(zoneIds[zone], tariffsFrom, random, cancellationToken);
            for (var park = 0; park < options.ParksPerZone; park++)
            {
                await CreateParkAsync(options, operatorId, zoneIds[zone], zone, park, slots, cancellationToken);
            }
        }

        var drivers = new List<CatalogueDriver>(options.Drivers);
        for (var i = 0; i < options.Drivers; i++)
        {
            drivers.Add(await CreateDriverAsync(FictionalDriver.Create(random, i), i, cancellationToken));
        }

        var wait = tariffsFrom - clock.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, clock, cancellationToken);
        }

        var sessions = new List<CatalogueSession>(options.OpenSessions);
        for (var i = 0; i < options.OpenSessions; i++)
        {
            // Spread over the catalogue, so every zone has open sessions.
            var slot = (int)((long)i * options.Slots / options.OpenSessions);
            var driver = drivers[i];
            var session = await RunAsync<OpenSession, ParkingSession>(use => use.HandleAsync(
                slots[slot].SlotId, driver.VehicleId, clock.GetUtcNow() + SessionPlan, driver.UserId, cancellationToken));
            sessions.Add(new CatalogueSession(session.Id, i, slot));
        }

        return new CatalogueManifest(options.Seed, clock.GetUtcNow(), operatorId, options.Zones, slots, drivers, sessions);
    }

    private Task<Tariff> CreateTariffAsync(Guid zoneId, DateTimeOffset validFrom, SplitMix64 random, CancellationToken cancellationToken)
    {
        // 0.80 to 2.40 EUR an hour, in steps of 0.20.
        var price = 0.60m + 0.20m * random.NextInclusive(9);
        return RunAsync<CreateTariff, Tariff>(
            use => use.HandleAsync(new TariffData(zoneId, validFrom, null, price, 0.50m, price * 8), null, cancellationToken));
    }

    private async Task CreateParkAsync(
        CatalogueOptions options, Guid operatorId, Guid zoneId, int zone, int park, List<CatalogueSlot> slots, CancellationToken cancellationToken)
    {
        var label = string.Create(CultureInfo.InvariantCulture, $"Z{zone + 1:00}-P{park + 1}");
        var data = new ParkData(
            $"Park {label}", 38.70 + zone * 0.01, -9.20 + park * 0.01, options.SlotsPerPark, ParkType.Garage, operatorId, zoneId);
        var created = await RunAsync<CreatePark, Park>(use => use.HandleAsync(data, null, cancellationToken));
        for (var number = 1; number <= options.SlotsPerPark; number++)
        {
            var code = string.Create(CultureInfo.InvariantCulture, $"{label}-{number:000}");
            var slot = await RunAsync<CreateSlot, ParkingSlot>(
                use => use.HandleAsync(new SlotData(created.Id, code, VehicleType.Car, true), null, cancellationToken));
            var sensor = await RunAsync<CreateSensor, Sensor>(
                use => use.HandleAsync(slot.Id, SensorModel, "1.0.0", null, cancellationToken));
            slots.Add(new CatalogueSlot(slot.Id, sensor.Id, created.Id, zoneId, zone));
        }
    }

    private async Task<CatalogueDriver> CreateDriverAsync(FictionalDriver driver, int position, CancellationToken cancellationToken)
    {
        var user = await RunAsync<RegisterDriver, User>(use => use.HandleAsync(driver.Name, driver.Email, null, cancellationToken));
        var vehicle = await RunAsync<AddVehicle, Vehicle>(
            use => use.HandleAsync(user.Id, VehicleType.Car, driver.Plate, null, cancellationToken));
        var token = string.Create(CultureInfo.InvariantCulture, $"tok_sim_{position}");
        var payment = await RunAsync<AddPaymentMethod, PaymentMethod>(
            use => use.HandleAsync(user.Id, PaymentMethodType.Card, token, null, cancellationToken));
        return new CatalogueDriver(user.Id, vehicle.Id, payment.Id);
    }

    private async Task<TResult> RunAsync<TUseCase, TResult>(Func<TUseCase, Task<Result<TResult>>> command)
        where TUseCase : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        var result = await command(scope.ServiceProvider.GetRequiredService<TUseCase>());
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException($"{typeof(TUseCase).Name} failed: {result.Error!.Code}: {result.Error.Detail}");
    }
}
