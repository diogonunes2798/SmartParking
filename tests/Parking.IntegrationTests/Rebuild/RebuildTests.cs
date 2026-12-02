extern alias workers;

using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MongoDB.Bson;
using Parking.Application.Analytics;
using Parking.Domain.Common;
using Parking.Infrastructure.Mongo.Analytics;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Rebuild;

namespace Parking.IntegrationTests.Rebuild;

/// <summary>H1 (spec sections 7.3 and 12; F4-REBUILD): total loss of Redis, same state afterwards, within 60 s.</summary>
[Trait("Category", "Integration")]
public sealed class RebuildTests(PostgresFixture postgres, MongoFixture mongo, RebuildRedisFixture redis)
    : IClassFixture<RebuildRedisFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Ago(int minutes) => DateTimeOffset.UtcNow.AddMinutes(-minutes);

    [Fact]
    [Trait("Scenario", "H1")]
    public async Task Run_AfterTotalLoss_RestoresTheSameStateAndCountsEachPaymentOnce()
    {
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
        var zone = Guid.CreateVersion7();
        var (first, second) = (await world.AddParkAsync(zone), await world.AddParkAsync(zone));
        var occupied = await world.AddSlotAsync(first);
        var freed = await world.AddSlotAsync(first);
        var inactive = await world.AddSlotAsync(first);
        await world.AddSlotAsync(first);                                   // never had an event
        var tied = await world.AddSlotAsync(second);
        var truck = await world.AddSlotAsync(second, VehicleType.Van);
        await world.EventAsync(first, occupied.Id, "free", Ago(20));
        await world.EventAsync(first, occupied.Id, "occupied", Ago(10));
        await world.EventAsync(first, freed.Id, "occupied", Ago(20));
        await world.EventAsync(first, freed.Id, "free", Ago(10));
        await world.EventAsync(first, inactive.Id, "occupied", Ago(10));
        var instant = Ago(5);
        // The greater id wins the tie; it says "occupied" and is stored first.
        await world.EventAsync(second, tied.Id, "occupied", instant, Guid.Parse("eeeeeeee-eeee-7eee-8eee-eeeeeeeeeeee"));
        await world.EventAsync(second, tied.Id, "free", instant, Guid.Parse("11111111-1111-7111-8111-111111111111"));
        await world.EventAsync(second, truck.Id, "occupied", Ago(3));
        await world.SettleAsync();
        await world.SetActiveAsync(first, inactive.Id, active: false);
        await world.PayAsync(first, occupied.Id, 5.00m);
        await world.SettleAsync();
        await world.PayAsync(first, occupied.Id, 7.00m);
        await world.PublishAsync();                                        // published, never consumed
        var before = await world.DumpAsync();
        Assert.Equal("occupied", await world.SlotStateAsync(tied.Id));
        Assert.Equal(2, await world.FreeCarsAsync(first.Id));
        Assert.Equal(5.00m, await world.RevenueAsync(occupied.Id));
        await redis.LoseAsync();

        var result = await world.Rebuilder.RunAsync(Ct);

        Assert.True(result!.Completed);
        Assert.True(await world.IsReadyAsync());
        Assert.Equal(before, await world.DumpAsync());
        await world.DrainDomainAsync();
        await world.DrainDomainAsync();
        Assert.Equal(12.00m, await world.RevenueAsync(occupied.Id));
        Assert.Equal(before, await world.DumpAsync());
    }

    [Fact]
    [Trait("Scenario", "H1")]
    public async Task Run_EventAcceptedButNeverProjected_IsApplied()
    {
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
        var park = await world.AddParkAsync();
        var slot = await world.AddSlotAsync(park);
        await world.SettleAsync();
        await world.EventAsync(park, slot.Id, "occupied", Ago(1));
        await redis.LoseAsync();

        await world.Rebuilder.RunAsync(Ct);

        Assert.Equal("occupied", await world.SlotStateAsync(slot.Id));
        Assert.Equal(0, await world.FreeCarsAsync(park.Id));
    }

    [Fact]
    public async Task Run_ConfigurationChangedAfterTheRebuild_IsStillApplied()
    {
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
        var park = await world.AddParkAsync();
        var slot = await world.AddSlotAsync(park);
        await world.AddSlotAsync(park);
        await world.SettleAsync();
        await redis.LoseAsync();
        await world.Rebuilder.RunAsync(Ct);
        await world.SettleAsync();
        Assert.Equal(2, await world.FreeCarsAsync(park.Id));

        // The rebuild stored the entity's own version, so the next one is newer and not "stale".
        await world.SetActiveAsync(park, slot.Id, active: false);
        await world.SettleAsync();

        Assert.Equal(1, await world.FreeCarsAsync(park.Id));
    }

    [Fact]
    public async Task Run_RedisLostHalfway_IsNotMarkedReadyAndTheNextRunRestoresIt()
    {
        var lose = false;
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis, configure: services =>
            Hook(services, async () =>
            {
                if (lose)
                {
                    lose = false;
                    await redis.LoseAsync();                               // the configuration is already loaded
                }
            }));
        var (park, slot) = await OccupiedSlotAsync(world);
        var before = await world.DumpAsync();
        await redis.LoseAsync();
        lose = true;

        var interrupted = await world.Rebuilder.RunAsync(Ct);

        Assert.False(interrupted!.Completed);
        Assert.False(await world.IsReadyAsync());
        Assert.True((await world.Rebuilder.RunAsync(Ct))!.Completed);
        Assert.Equal(before, await world.DumpAsync());
        Assert.Equal("occupied", await world.SlotStateAsync(slot));
        Assert.Equal(0, await world.FreeCarsAsync(park));
    }

    [Fact]
    public async Task Run_FailsWhileApplyingEvents_LeavesTheStateNotReady()
    {
        var fail = false;
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis, configure: services =>
            Hook(services, () => fail ? throw new TimeoutException("MongoDB stopped answering.") : Task.CompletedTask));
        await OccupiedSlotAsync(world);
        await redis.LoseAsync();
        fail = true;

        await Assert.ThrowsAsync<TimeoutException>(() => world.Rebuilder.RunAsync(Ct));

        Assert.False(await world.IsReadyAsync());
    }

    [Fact]
    public async Task Run_StateAlreadyReady_DoesNothing()
    {
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
        await world.AddParkAsync();
        await world.Redis.StringSetAsync("state:ready", "1");

        Assert.Null(await world.Rebuilder.RunAsync(Ct));
        Assert.Empty(await world.DumpAsync());
    }

    /// <summary>
    /// The window the order independence exists for: the rebuild has read MongoDB, newer and older
    /// events arrive and are projected, and then the rebuild applies what it had read.
    /// </summary>
    [Fact]
    [Trait("Scenario", "H1")]
    public async Task Run_EventsProjectedBetweenItsReadAndItsWrite_KeepTheNewestState()
    {
        Func<Task>? arrive = null;
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis, configure: services =>
            Hook(services, after: async () =>
            {
                if (arrive is { } events)
                {
                    arrive = null;
                    await events();
                }
            }));
        var park = await world.AddParkAsync();
        var (changing, steady) = ((await world.AddSlotAsync(park)).Id, (await world.AddSlotAsync(park)).Id);
        await world.EventAsync(park, changing, "occupied", Ago(10));
        await world.EventAsync(park, steady, "occupied", Ago(10));
        await world.SettleAsync();
        await redis.LoseAsync();
        arrive = async () =>
        {
            await world.EventAsync(park, changing, "free", Ago(1));        // newer than what was read
            await world.EventAsync(park, steady, "free", Ago(20));         // older: must not win
            await world.DrainOccupancyAsync();
            Assert.Equal("free", await world.SlotStateAsync(changing));    // projected before the rebuild writes
        };

        var result = await world.Rebuilder.RunAsync(Ct);

        Assert.True(result!.Completed);
        Assert.Null(arrive);
        await world.SettleAsync();
        Assert.Equal("free", await world.SlotStateAsync(changing));
        Assert.Equal("occupied", await world.SlotStateAsync(steady));
        Assert.Equal(1, await world.FreeCarsAsync(park.Id));
    }

    [Fact]
    [Trait("Scenario", "H1")]
    public async Task Run_FiveThousandSlots_CompletesWithinSixtySeconds()
    {
        await using var world = await RebuildWorld.CreateAsync(postgres, mongo, redis);
        await using (var seed = world.DataSource.CreateCommand(
            """
            INSERT INTO core.parks (id, name, latitude, longitude, capacity, type, operator_id, zone_id, version)
            SELECT gen_random_uuid(), 'P' || n, 38.7, -9.1, 100, 'Garage', gen_random_uuid(), gen_random_uuid(), 1 FROM generate_series(1, 50) n;
            INSERT INTO core.slots (id, park_id, code, vehicle_type, is_active, version)
            SELECT gen_random_uuid(), p.id, 'S' || n, 'Car', true, 1 FROM core.parks p CROSS JOIN generate_series(1, 100) n;
            """))
        {
            await seed.ExecuteNonQueryAsync(Ct);
        }

        var slots = await world.Services.GetRequiredService<IAnalyticsSlotSource>().ListAsync(Ct);
        Assert.Equal(5000, slots.Count);
        // Three events per slot; the latest says "occupied" for every second slot.
        var documents = slots.SelectMany((slot, index) => Enumerable.Range(0, 3).Select(i => new BsonDocument
        {
            { "_id", Binary(Guid.CreateVersion7()) },
            { "sensorId", Binary(Guid.CreateVersion7()) },
            { "slotId", Binary(slot.SlotId) },
            { "parkId", Binary(slot.ParkId) },
            { "zoneId", Binary(slot.ZoneId) },
            { "type", i == 2 && index % 2 == 0 ? "occupied" : "free" },
            { "occurredAt", Ago(30 - i).UtcDateTime },
            { "receivedAt", Ago(30 - i).UtcDateTime },
        }));
        await mongo.Client.GetDatabase(world.MongoDatabase).GetCollection<BsonDocument>("occupancy_events")
            .InsertManyAsync(documents, cancellationToken: Ct);
        var stopwatch = Stopwatch.StartNew();

        var result = await world.Rebuilder.RunAsync(Ct);

        Assert.True(result!.Completed);
        Assert.InRange(stopwatch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(60));
        Assert.Equal((50, 5000, 5000), (result.Parks, result.Slots, result.Events));
        var free = 0L;
        foreach (var parkId in slots.Select(slot => slot.ParkId).Distinct())
        {
            free += await world.FreeCarsAsync(parkId);
        }

        Assert.Equal(2500, free);
    }

    [Fact]
    public async Task Worker_ColdStartWithEmptyStores_MarksTheStateReady()
    {
        await using var world = await RebuildWorld.CreateAsync(
            postgres, mongo, redis, new() { ["Rebuild:Enabled"] = "true", ["Rebuild:PollInterval"] = "00:00:00.100" });
        var worker = world.Services.GetServices<IHostedService>().OfType<AvailabilityRebuildWorker>().Single();

        await worker.StartAsync(Ct);
        try
        {
            // The worker's timer follows the world's clock.
            for (var i = 0; i < 100 && !await world.IsReadyAsync(); i++)
            {
                world.Clock.Advance(TimeSpan.FromMilliseconds(100));
                await Task.Delay(50, Ct);
            }
        }
        finally
        {
            await worker.StopAsync(Ct);
        }

        Assert.True(await world.IsReadyAsync());
    }

    private static BsonBinaryData Binary(Guid id) => new(id, GuidRepresentation.Standard);

    private static async Task<(Guid ParkId, Guid SlotId)> OccupiedSlotAsync(RebuildWorld world)
    {
        var park = await world.AddParkAsync();
        var slot = await world.AddSlotAsync(park);
        await world.EventAsync(park, slot.Id, "occupied", Ago(1));
        await world.SettleAsync();
        return (park.Id, slot.Id);
    }

    /// <summary>
    /// Runs <paramref name="before"/> when the rebuild asks for the events (after the configuration),
    /// and <paramref name="after"/> once they were read and before they are applied.
    /// </summary>
    private static void Hook(IServiceCollection services, Func<Task>? before = null, Func<Task>? after = null) =>
        services.AddSingleton<IOccupancyHistory>(provider =>
            new HookedHistory(ActivatorUtilities.CreateInstance<MongoOccupancyHistory>(provider), before, after));

    private sealed class HookedHistory(IOccupancyHistory inner, Func<Task>? before, Func<Task>? after) : IOccupancyHistory
    {
        public Task<IReadOnlyList<ReceivedSlotEvents>> ReceivedSinceAsync(
            DateTimeOffset receivedSince, DateTimeOffset countedAfter, DateTimeOffset? boundary, CancellationToken cancellationToken) =>
            inner.ReceivedSinceAsync(receivedSince, countedAfter, boundary, cancellationToken);

        public async Task<IReadOnlyList<SlotStateEvent>> LatestBeforeAsync(
            IReadOnlyCollection<Guid> slotIds, DateTimeOffset instant, CancellationToken cancellationToken)
        {
            await (before?.Invoke() ?? Task.CompletedTask);
            var read = await inner.LatestBeforeAsync(slotIds, instant, cancellationToken);
            await (after?.Invoke() ?? Task.CompletedTask);
            return read;
        }

        public Task<IReadOnlyList<SlotStateEvent>> BetweenAsync(
            IReadOnlyCollection<Guid> slotIds, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken) =>
            inner.BetweenAsync(slotIds, from, until, cancellationToken);
    }
}
