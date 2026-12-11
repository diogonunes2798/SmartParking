using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.Domain.Common;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// Scenario D1 for occupancy (spec sections 6.1, 7.4 and 12; Q12, Q13; F4-D1, F4-D5, F4-AGG): known
/// events give exactly the expected occupied and available slot-seconds and transitions per UTC hour,
/// day, ISO week and month. Every expected value below is worked out by hand from the events; none
/// comes from the aggregator's code.
/// </summary>
public abstract class OccupancyAggregationScenarios(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    protected abstract string Variant { get; }

    private const string Occupied = "occupied";
    private const string Free = "free";

    // Two event ids whose byte order is known: Low < High.
    private static readonly Guid Low = Guid.Parse("11111111-1111-7111-8111-111111111111");
    private static readonly Guid High = Guid.Parse("eeeeeeee-eeee-7eee-8eee-eeeeeeeeeeee");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task Run_KnownEvents_AggregatesExactlyAndRecomputesLateOnes()
    {
        // Wednesday 2027-03-31 and Thursday 04-01 share an ISO week and not a month. The session's time
        // zone is not UTC on purpose.
        await using var world = await AggregationWorld.CreateAsync(
            postgres, mongo, redis, At(4, 1, 2, 30), ";Timezone=Europe/Lisbon", variant: Variant);
        var (park, slots) = await world.SeedAsync((VehicleType.Car, true), (VehicleType.Van, true), (VehicleType.Car, false));
        var (a, b, inactive) = (slots[0].Id, slots[1].Id, slots[2].Id);
        Task<AppendOutcome> Event(Guid slot, string type, DateTimeOffset at, Guid? id = null) =>
            world.AppendAsync(park.Id, park.ZoneId, slot, type, at, id);

        await Event(a, Occupied, At(3, 31, 21, 15));
        await Event(a, Free, At(3, 31, 22, 0));            // exactly on an hour boundary
        await Event(a, Occupied, At(3, 31, 22, 30));
        await Event(a, Occupied, At(3, 31, 22, 45));       // repeated state: no transition
        var duplicated = Guid.CreateVersion7();
        await Event(a, Free, At(3, 31, 22, 50), duplicated);
        Assert.Equal(AppendOutcome.Duplicate, await Event(a, Free, At(3, 31, 22, 50), duplicated));
        await Event(b, Occupied, At(3, 31, 21, 0));        // carried through the quiet hours that follow
        await Event(b, Occupied, At(4, 1, 1, 30), High);   // same millisecond: the greater id wins (occupied),
        await Event(b, Free, At(4, 1, 1, 30), Low);        // whatever the order they were stored in
        await Event(b, Occupied, At(4, 1, 1, 45), Guid.Parse("11111111-1111-7111-8111-111111111110"));   // here the smaller id is stored first
        await Event(b, Free, At(4, 1, 1, 45), Guid.Parse("eeeeeeee-eeee-7eee-8eee-eeeeeeeeeee0"));
        await Event(inactive, Occupied, At(3, 31, 21, 30));

        await world.Aggregator.RunAsync(Ct);

        // Closed hours: 21, 22, 23 on 03-31 and 00, 01 on 04-01.
        await AssertRowsAsync(world, "hour", a,
            (At(3, 31, 21, 0), 2700, 3600, 1), (At(3, 31, 22, 0), 1200, 3600, 3), (At(3, 31, 23, 0), 0, 3600, 0),
            (At(4, 1, 0, 0), 0, 3600, 0), (At(4, 1, 1, 0), 0, 3600, 0));
        await AssertRowsAsync(world, "hour", b,
            (At(3, 31, 21, 0), 3600, 3600, 1), (At(3, 31, 22, 0), 3600, 3600, 0), (At(3, 31, 23, 0), 3600, 3600, 0),
            (At(4, 1, 0, 0), 3600, 3600, 0), (At(4, 1, 1, 0), 2700, 3600, 1));
        await AssertRowsAsync(world, "day", a, (At(3, 31, 0, 0), 3900, 10800, 4), (At(4, 1, 0, 0), 0, 7200, 0));
        await AssertRowsAsync(world, "day", b, (At(3, 31, 0, 0), 10800, 10800, 1), (At(4, 1, 0, 0), 6300, 7200, 1));
        await AssertRowsAsync(world, "week", a, (At(3, 29, 0, 0), 3900, 18000, 4));
        await AssertRowsAsync(world, "week", b, (At(3, 29, 0, 0), 17100, 18000, 2));
        await AssertRowsAsync(world, "month", a, (At(3, 1, 0, 0), 3900, 10800, 4), (At(4, 1, 0, 0), 0, 7200, 0));
        await AssertRowsAsync(world, "month", b, (At(3, 1, 0, 0), 10800, 10800, 1), (At(4, 1, 0, 0), 6300, 7200, 1));
        await AssertRowsAsync(world, "hour", inactive);
        Assert.Equal((park.Id, park.ZoneId, "Van"), await world.DimensionsAsync("week", b));

        // The stored rate is occupied over available (Q12), at every level.
        Assert.Equal([0.75m, 0.333333m, 0m, 0m, 0m], await world.RatesAsync("hour", a));
        Assert.Equal([0.361111m, 0m], await world.RatesAsync("day", a));
        Assert.Equal([0.95m], await world.RatesAsync("week", b));

        // The same data again changes nothing.
        var first = await world.DumpAsync();
        await world.Aggregator.RunAsync(Ct);
        Assert.Equal(first, await world.DumpAsync());

        // Two events arrive late, for hours already computed, and the next hour closes.
        world.Clock.Advance(TimeSpan.FromHours(1));        // 03:30
        await Event(a, Free, At(3, 31, 21, 30));           // between two events: later hours change too
        await Event(a, Occupied, At(3, 31, 23, 20));       // nothing after it: carried to the last closed hour

        await world.Aggregator.RunAsync(Ct);

        await AssertRowsAsync(world, "hour", a,
            (At(3, 31, 21, 0), 900, 3600, 2), (At(3, 31, 22, 0), 1200, 3600, 2), (At(3, 31, 23, 0), 2400, 3600, 1),
            (At(4, 1, 0, 0), 3600, 3600, 0), (At(4, 1, 1, 0), 3600, 3600, 0), (At(4, 1, 2, 0), 3600, 3600, 0));
        await AssertRowsAsync(world, "day", a, (At(3, 31, 0, 0), 4500, 10800, 5), (At(4, 1, 0, 0), 10800, 10800, 0));
        await AssertRowsAsync(world, "day", b, (At(3, 31, 0, 0), 10800, 10800, 1), (At(4, 1, 0, 0), 6300, 10800, 1));
        await AssertRowsAsync(world, "week", a, (At(3, 29, 0, 0), 15300, 21600, 5));
        await AssertRowsAsync(world, "week", b, (At(3, 29, 0, 0), 17100, 21600, 2));
        await AssertRowsAsync(world, "month", a, (At(3, 1, 0, 0), 4500, 10800, 5), (At(4, 1, 0, 0), 10800, 10800, 0));

        // Quiet hours: the last run read the late events once more (overlap); the next one reads nothing,
        // so the hour it closes can only come from the state before it.
        world.Clock.Advance(TimeSpan.FromHours(1));        // 04:30
        await world.Aggregator.RunAsync(Ct);
        world.Clock.Advance(TimeSpan.FromHours(1));        // 05:30
        await world.Aggregator.RunAsync(Ct);

        Assert.Equal((At(4, 1, 4, 0), 3600m, 3600m, 0), (await world.RowsAsync("hour", a))[^1]);
        Assert.Equal((At(4, 1, 4, 0), 0m, 3600m, 0), (await world.RowsAsync("hour", b))[^1]);
        await AssertRowsAsync(world, "day", a, (At(3, 31, 0, 0), 4500, 10800, 5), (At(4, 1, 0, 0), 18000, 18000, 0));
    }

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task Run_InterruptedWhileExtendingTheHistoryBackwards_NextRunComputesEverySlot()
    {
        FailingSummaryStore? store = null;
        await using var world = await AggregationWorld.CreateAsync(
            postgres, mongo, redis, At(4, 10, 2, 30), variant: Variant, configure: services =>
            {
                var real = services.Single(service => service.ServiceType == typeof(IOccupancySummaryStore));
                services.Remove(real);
                services.AddSingleton<IOccupancySummaryStore>(provider => store = new FailingSummaryStore(
                    (IOccupancySummaryStore)ActivatorUtilities.CreateInstance(provider, real.ImplementationType!)));
            });
        var (park, slots) = await world.SeedAsync((VehicleType.Car, true), (VehicleType.Car, true));
        var (late, quiet) = (slots[0].Id, slots[1].Id);
        await world.AppendAsync(park.Id, park.ZoneId, late, Occupied, At(4, 10, 0, 30));
        await world.Aggregator.RunAsync(Ct);

        // An event three days older than anything computed extends the history of every slot, in
        // chunks of one day. The run stops after the first chunk.
        world.Clock.Advance(TimeSpan.FromMinutes(10));
        await world.AppendAsync(park.Id, park.ZoneId, late, Occupied, At(4, 7, 0, 30));
        store!.FailAfter = 1;
        await Assert.ThrowsAsync<IOException>(() => world.Aggregator.RunAsync(Ct));

        await world.Aggregator.RunAsync(Ct);

        // The earlier start is recorded once the run completes.
        Assert.Equal(At(4, 7, 0, 0), (await store.GetStateAsync(Ct))!.From);
        // Every closed hour from 04-07 00:00 to 04-10 02:00, for both slots.
        var hours = Enumerable.Range(0, 74).Select(hour => At(4, 7, 0, 0).AddHours(hour)).ToList();
        Assert.Equal(hours, (await world.RowsAsync("hour", quiet)).Select(row => row.Period));
        Assert.Equal(hours, (await world.RowsAsync("hour", late)).Select(row => row.Period));
        await AssertRowsAsync(world, "day", quiet,
            (At(4, 7, 0, 0), 0, 86400, 0), (At(4, 8, 0, 0), 0, 86400, 0), (At(4, 9, 0, 0), 0, 86400, 0), (At(4, 10, 0, 0), 0, 7200, 0));
    }

    [Fact]
    public async Task Run_SlotMovedAfterAggregation_RecomputationKeepsTheRecordedDimensions()
    {
        await using var world = await AggregationWorld.CreateAsync(postgres, mongo, redis, At(4, 1, 2, 30), variant: Variant);
        var (park, slots) = await world.SeedAsync((VehicleType.Car, true));
        var slot = slots[0].Id;
        await world.AppendAsync(park.Id, park.ZoneId, slot, Occupied, At(4, 1, 0, 30));
        await world.Aggregator.RunAsync(Ct);

        var (other, _) = await world.SeedAsync();
        await world.ExecuteAsync("UPDATE core.slots SET park_id = $1, vehicle_type = 'Van' WHERE id = $2", other.Id, slot);
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await world.AppendAsync(other.Id, other.ZoneId, slot, Free, At(4, 1, 0, 45));
        await world.Aggregator.RunAsync(Ct);

        await AssertRowsAsync(world, "hour", slot, (At(4, 1, 0, 0), 900, 3600, 2), (At(4, 1, 1, 0), 0, 3600, 0));
        Assert.Equal((park.Id, park.ZoneId, "Car"), await world.DimensionsAsync("hour", slot));
        Assert.Equal((park.Id, park.ZoneId, "Car"), await world.DimensionsAsync("month", slot));
    }

    [Fact]
    public async Task Run_LateEventBeforeTheArchivedBoundary_DoesNotRecomputeArchivedHours()
    {
        await using var world = await AggregationWorld.CreateAsync(postgres, mongo, redis, At(4, 1, 2, 30), variant: Variant);
        var (park, slots) = await world.SeedAsync((VehicleType.Car, true));
        var slot = slots[0].Id;
        await world.AppendAsync(park.Id, park.ZoneId, slot, Occupied, At(3, 31, 22, 30));
        await world.Aggregator.RunAsync(Ct);
        var archived = await world.RowsAsync("day", slot);
        // As the lifecycle will after archiving everything before 04-01 (F4-D1).
        await world.ExecuteAsync("UPDATE analytics.aggregation_state SET archived_before = $1", At(4, 1, 0, 0));
        world.Clock.Advance(TimeSpan.FromMinutes(10));
        await world.AppendAsync(park.Id, park.ZoneId, slot, Free, At(3, 31, 23, 40));

        var result = await world.Aggregator.RunAsync(Ct);

        Assert.Equal(1, result.LateBeforeArchive);
        Assert.Equal(archived[0], (await world.RowsAsync("day", slot))[0]);
        // The hours after the boundary start from the late event's state.
        await AssertRowsAsync(world, "hour", slot,
            (At(3, 31, 22, 0), 1800, 3600, 1), (At(3, 31, 23, 0), 3600, 3600, 0),
            (At(4, 1, 0, 0), 0, 3600, 0), (At(4, 1, 1, 0), 0, 3600, 0));
    }

    private static DateTimeOffset At(int month, int day, int hour, int minute) => new(2027, month, day, hour, minute, 0, TimeSpan.Zero);

    private static async Task AssertRowsAsync(
        AggregationWorld world, string level, Guid slotId, params (DateTimeOffset Period, int Occupied, int Available, int Transitions)[] expected) =>
        Assert.Equal(
            expected.Select(row => (row.Period, (decimal)row.Occupied, (decimal)row.Available, row.Transitions)),
            await world.RowsAsync(level, slotId));
}
