using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Availability;
using Parking.Application.Ingestion;
using Parking.Domain.Common;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// V-PG (F6, decision 42a): availability is counted from the catalogue and the slot states at each read, with
/// the rules of variant H: a slot without events is free, an inactive one is not counted, and an unknown
/// id has none free. The shared scenarios C1 and L1 run over the API in step 4 of the phase.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresAvailabilityTests(MonolithicDatabaseFixture database)
    : IClassFixture<MonolithicDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid zone = Guid.CreateVersion7();
    private readonly Guid operatorId = Guid.CreateVersion7();
    private readonly Guid near = Guid.CreateVersion7();
    private readonly Guid far = Guid.CreateVersion7();
    private readonly Guid occupied = Guid.CreateVersion7();
    private readonly Guid freedAgain = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IAvailabilityReadModel Availability => database.Services.GetRequiredService<IAvailabilityReadModel>();

    private INearbyParks Nearby => database.Services.GetRequiredService<INearbyParks>();

    public async ValueTask InitializeAsync()
    {
        // The parks too: the nearby query sees every park of the database.
        await database.ExecuteAsync("TRUNCATE ingest.occupancy_events, ingest.slot_state, core.parks CASCADE", Ct);
        // near: 38.7107,-9.1366; far: about 5.5 km north.
        await database.ExecuteAsync(
            $"""
            INSERT INTO core.parks (id, name, capacity, type, operator_id, zone_id, version, latitude, longitude) VALUES
                ('{near}', 'Near', 10, 'Garage', '{operatorId}', '{zone}', 1, 38.7107, -9.1366),
                ('{far}', 'Far', 10, 'Garage', '{operatorId}', '{zone}', 1, 38.7600, -9.1366);
            INSERT INTO core.slots (id, park_id, code, vehicle_type, is_active, version) VALUES
                ('{occupied}', '{near}', 'A1', 'Car', true, 1),
                ('{freedAgain}', '{near}', 'A2', 'Car', true, 1),
                (gen_random_uuid(), '{near}', 'A3', 'Van', true, 1),
                (gen_random_uuid(), '{near}', 'A4', 'Car', false, 1),
                (gen_random_uuid(), '{far}', 'B1', 'Motorcycle', true, 1);
            """, Ct);
        var events = database.Services.GetRequiredService<IOccupancyEventStore>();
        await events.AppendAsync(Event(occupied, "occupied", At), Ct);
        await events.AppendAsync(Event(freedAgain, "occupied", At), Ct);
        await events.AppendAsync(Event(freedAgain, "free", At.AddSeconds(1)), Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task GetAsync_Park_CountsTheActiveSlotsThatAreFreeByType()
    {
        var snapshot = await Availability.GetAsync(new AvailabilityQuery(AvailabilityScope.Park, near, null), Ct);

        Assert.NotNull(snapshot);
        Assert.Equal((1L, 1L, 0L), (snapshot.Free[VehicleType.Car], snapshot.Free[VehicleType.Van], snapshot.Free[VehicleType.Motorcycle]));
        Assert.Equal(2, snapshot.Total);
        Assert.Null(snapshot.Parks);
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task GetAsync_ZoneWithAVehicleType_CountsThatTypeAlone()
    {
        var snapshot = await Availability.GetAsync(new AvailabilityQuery(AvailabilityScope.Zone, zone, VehicleType.Motorcycle), Ct);

        Assert.Equal([VehicleType.Motorcycle], snapshot!.Free.Keys);
        Assert.Equal(1, snapshot.Total);
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task GetAsync_Operator_ListsEachOfItsParksInIdOrderAndTheirSum()
    {
        var snapshot = await Availability.GetAsync(new AvailabilityQuery(AvailabilityScope.Operator, operatorId, null), Ct);

        Assert.Equal(new[] { near, far }.Order(), snapshot!.Parks!.Select(park => park.ParkId));
        Assert.Equal(2, snapshot.Parks!.Single(park => park.ParkId == near).Total);
        Assert.Equal(1, snapshot.Parks!.Single(park => park.ParkId == far).Total);
        Assert.Equal(3, snapshot.Total);
    }

    [Fact]
    [Trait("Scenario", "C1")]
    public async Task GetAsync_UnknownPark_HasNoneFree()
    {
        var snapshot = await Availability.GetAsync(new AvailabilityQuery(AvailabilityScope.Park, Guid.CreateVersion7(), null), Ct);

        Assert.Equal((0L, 3), (snapshot!.Total, snapshot.Free.Count));
    }

    [Fact]
    [Trait("Scenario", "L1")]
    public async Task FindAsync_Radius_ReturnsTheParksWithinItWithDistanceNameAndFreeSlots()
    {
        var parks = await Nearby.FindAsync(38.7117, -9.1366, 1000, Ct);

        var park = Assert.Single(parks!);
        Assert.Equal((near, "Near", 2L), (park.ParkId, park.Name, park.Total));
        // 0.001 degrees of latitude.
        Assert.InRange(park.DistanceMetres, 110, 113);
        Assert.Equal(2, (await Nearby.FindAsync(38.7117, -9.1366, 10_000, Ct))!.Count);
    }

    private OccupancyEvent Event(Guid slot, string type, DateTimeOffset occurredAt) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), slot, near, zone, type, occurredAt, At, null, null);
}
