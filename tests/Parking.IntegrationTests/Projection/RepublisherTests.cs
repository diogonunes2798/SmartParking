using System.Diagnostics;
using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Republishing;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Redis;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// Spec section 7.1 step 7 (F3 step 9, F3-REPUB): events still <c>pending</c> after
/// <c>Republisher:Age</c> are added to the stream again in bounded batches, so no accepted event
/// is lost when Redis was unavailable, the stream was lost or its entries were trimmed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RepublisherTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, PausableRedisFixture pausable)
    : IClassFixture<PausableRedisFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ingest_RedisPausedDuringIngestion_EveryAcceptedEventIsProjected()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis, pausable.ConnectionString, pausable.Connection);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var now = world.Factory.Clock.GetUtcNow();

        // Opens the API's Redis connection first, so the paused requests wait on XADD, not on connecting.
        await PostAsync(client, Guid.CreateVersion7(), sensorId, slotId, "free", now.AddMinutes(-10));

        var accepted = new List<Guid>();
        var durations = new List<TimeSpan>();
        await pausable.PauseAsync(Ct);
        try
        {
            for (var i = 0; i < 5; i++)
            {
                var eventId = Guid.CreateVersion7();
                var watch = Stopwatch.StartNew();
                await PostAsync(client, eventId, sensorId, slotId, i % 2 == 0 ? "occupied" : "free", now.AddMinutes(-9 + i));
                durations.Add(watch.Elapsed);
                accepted.Add(eventId);
            }
        }
        finally
        {
            await pausable.UnpauseAsync(Ct);
        }

        // The 1 s publish timeout (F3-STREAM) fired and bounded each request.
        Assert.All(durations, d => Assert.True(d < TimeSpan.FromSeconds(2.5), $"202 took {d}"));
        Assert.Contains(durations, d => d >= TimeSpan.FromSeconds(0.9));

        var projector = world.Projector();
        await ProjectionWorld.DrainAsync(projector, Ct);
        world.WorkerClock.Advance(TimeSpan.FromSeconds(31));
        await world.Republisher().RepublishAsync(Ct);
        await ProjectionWorld.DrainAsync(projector, Ct);

        foreach (var eventId in accepted)
        {
            Assert.False(await world.IsPendingAsync(eventId, Ct), $"event {eventId} is still pending");
        }

        var slot = await RedisState.SlotAsync(world.Redis, slotId);
        Assert.Equal(accepted[^1].ToString(), slot["eventId"]);
        Assert.Equal("occupied", slot["state"]);
        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    public async Task Republish_StreamKeyLost_RepublishesAndProjectorRecreatesGroup()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (slotId, eventIds) = await AcceptAsync(world, 3);
        var projector = world.Projector();
        await ProjectionWorld.DrainAsync(projector, Ct);
        await SetPendingAsync(world, eventIds);
        await world.Redis.KeyDeleteAsync(world.StreamKey);
        await world.Redis.KeyDeleteAsync($"slot:{slotId}");
        world.WorkerClock.Advance(TimeSpan.FromSeconds(31));

        var result = await world.Republisher().RepublishAsync(Ct);
        await ProjectionWorld.DrainAsync(projector, Ct);

        Assert.Equal(3, result.Republished);
        Assert.Equal(RepublishStop.Drained, result.Stop);
        Assert.Equal(eventIds[^1].ToString(), (await RedisState.SlotAsync(world.Redis, slotId))["eventId"]);
        foreach (var eventId in eventIds)
        {
            Assert.False(await world.IsPendingAsync(eventId, Ct));
        }
    }

    [Fact]
    public async Task Republish_EntryDeletedBeforeProjection_RepublishedDespiteUnknownLag()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var projector = world.Projector();
        await ProjectionWorld.DrainAsync(projector, Ct);
        var (slotId, eventIds) = await AcceptAsync(world, 3);
        // Delete the middle entry: a gap between undelivered entries makes Redis report the group's lag
        // as null (redis.io, XINFO GROUPS). Deleting only leading entries does not: Redis 8.12 then
        // reports the remaining length.
        var entries = await world.Redis.StreamRangeAsync(world.StreamKey);
        await world.Redis.StreamDeleteAsync(world.StreamKey, [entries[1].Id]);
        var group = Assert.Single(await world.Redis.StreamGroupInfoAsync(world.StreamKey), g => g.Name == world.Group);
        Assert.Null(group.Lag);
        world.WorkerClock.Advance(TimeSpan.FromSeconds(31));

        var result = await world.Republisher(maxBacklog: 0).RepublishAsync(Ct);
        await ProjectionWorld.DrainAsync(projector, Ct);

        Assert.Equal(3, result.Republished);
        Assert.Equal(eventIds[^1].ToString(), (await RedisState.SlotAsync(world.Redis, slotId))["eventId"]);
        foreach (var eventId in eventIds)
        {
            Assert.False(await world.IsPendingAsync(eventId, Ct));
        }
    }

    [Fact]
    public async Task Republish_EventsYoungerThanAge_AreNotRepublished()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        await AcceptAsync(world, 2);
        var before = await world.Redis.StreamLengthAsync(world.StreamKey);
        world.WorkerClock.Advance(TimeSpan.FromSeconds(29));

        var result = await world.Republisher().RepublishAsync(Ct);

        Assert.Equal(0, result.Republished);
        Assert.Equal(before, await world.Redis.StreamLengthAsync(world.StreamKey));
    }

    [Fact]
    public async Task Republish_BoundedBatches_DrainsEveryStaleEventInOneRound()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (_, eventIds) = await AcceptAsync(world, 5);
        var before = await world.Redis.StreamLengthAsync(world.StreamKey);
        world.WorkerClock.Advance(TimeSpan.FromSeconds(31));
        var republisher = world.Republisher(batchSize: 2, maxBacklog: 1000);

        var first = await republisher.RepublishAsync(Ct);
        var second = await republisher.RepublishAsync(Ct);

        Assert.Equal(5, first.Republished);
        Assert.Equal(RepublishStop.Drained, first.Stop);
        Assert.Equal(5, second.Republished);
        Assert.Equal(before + 10, await world.Redis.StreamLengthAsync(world.StreamKey));
        var republished = (await world.Redis.StreamRangeAsync(world.StreamKey)).Skip((int)before).Select(e => Guid.Parse(e["eventId"].ToString()));
        Assert.Equal(eventIds.Concat(eventIds).Order(), republished.Order());
    }

    [Fact]
    public async Task Republish_ProjectorBacklogAboveLimit_SkipsTheRound()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        await ProjectionWorld.DrainAsync(world.Projector(), Ct);
        await AcceptAsync(world, 3);
        var before = await world.Redis.StreamLengthAsync(world.StreamKey);
        world.WorkerClock.Advance(TimeSpan.FromSeconds(31));

        var result = await world.Republisher(maxBacklog: 2).RepublishAsync(Ct);

        Assert.Equal(0, result.Republished);
        Assert.Equal(RepublishStop.Backlog, result.Stop);
        Assert.Equal(before, await world.Redis.StreamLengthAsync(world.StreamKey));
    }

    [Fact]
    public async Task StaleQuery_Plan_IsAnIndexScanOfPendingReceivedWithoutSort()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        await AcceptAsync(world, 3);
        var database = mongo.Client.GetDatabase(world.Database);
        await new Infrastructure.Mongo.MongoIndexInitializer(database).InitializeAsync(Ct);
        var cutoff = DateTime.UtcNow.AddSeconds(31);
        var after = DateTime.UtcNow.AddHours(-1);

        // The query of MongoStalePendingEvents, explained (mongodb.md: hot queries have a plan test).
        var explain = await database.RunCommandAsync<BsonDocument>(
            new BsonDocument
            {
                {
                    "explain", new BsonDocument
                    {
                        { "find", "occupancy_events" },
                        { "filter", Infrastructure.Mongo.Ingestion.MongoStalePendingEvents.Filter(cutoff, after) },
                        { "sort", Infrastructure.Mongo.Ingestion.MongoStalePendingEvents.Sort },
                        { "limit", 100 },
                    }
                },
                { "verbosity", "queryPlanner" },
            },
            cancellationToken: Ct);

        var winning = explain["queryPlanner"]["winningPlan"].ToJson();
        Assert.Contains("\"indexName\" : \"ix_pending_received\"", winning, StringComparison.Ordinal);
        Assert.Contains("IXSCAN", winning, StringComparison.Ordinal);
        Assert.DoesNotContain("\"SORT\"", winning, StringComparison.Ordinal);
        Assert.DoesNotContain("COLLSCAN", winning, StringComparison.Ordinal);
    }

    private static async Task PostAsync(HttpClient client, Guid eventId, Guid sensorId, Guid slotId, string type, DateTimeOffset at)
    {
        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, type, IngestionApi.Utc(at)), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    /// <summary>Accepts <paramref name="count"/> events, alternating states, on a new configured slot.</summary>
    private static async Task<(Guid SlotId, List<Guid> EventIds)> AcceptAsync(ProjectionWorld world, int count)
    {
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var now = world.Factory.Clock.GetUtcNow();
        var eventIds = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var eventId = Guid.CreateVersion7();
            await PostAsync(client, eventId, sensorId, slotId, i % 2 == 0 ? "occupied" : "free", now.AddMinutes(-10 + i));
            eventIds.Add(eventId);

            // Distinct receivedAt values: the republisher's cursor moves past a whole millisecond.
            world.Factory.Clock.Advance(TimeSpan.FromMilliseconds(1));
        }

        return (slotId, eventIds);
    }

    /// <summary>
    /// Puts <c>pending</c> back, as if the projection had been lost with Redis before the projector
    /// cleared it (the state the availability rebuild handles otherwise).
    /// </summary>
    private static async Task SetPendingAsync(ProjectionWorld world, List<Guid> eventIds) =>
        await world.Events.UpdateManyAsync(
            new BsonDocument("_id", new BsonDocument("$in", new BsonArray(eventIds.Select(id => new BsonBinaryData(id, GuidRepresentation.Standard))))),
            new BsonDocument("$set", new BsonDocument("pending", true)),
            cancellationToken: Ct);
}
