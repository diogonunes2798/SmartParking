using System.Net;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Redis;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// Failure cases 9 to 12 of F3-PLAN and the advisor's points on the projector (F3-PROJ): a stopped
/// consumer's messages are claimed; XACK comes only after <c>pending</c> is removed, and a failed
/// pass is retried from the consumer's own history at once; a lost group is recreated; a
/// malformed entry does not stall the batch; a stale event is still acknowledged.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProjectorRecoveryTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private const string UnreachableMongo = "mongodb://127.0.0.1:1/?directConnection=true&serverSelectionTimeoutMS=500&connectTimeoutMS=500";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Project_MessagesOfStoppedConsumer_AreClaimedAndApplied()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (slotId, eventId) = await AcceptOneAsync(world, "occupied");
        var projector = world.Projector(claimMinIdle: TimeSpan.FromMilliseconds(100));
        await ProjectionWorld.DrainAsync(projector, Ct);
        var (_, eventId2) = await AcceptOneAsync(world, "occupied", slotId);

        // A consumer that read the message and stopped before acknowledging it.
        var read = await world.Redis.StreamReadGroupAsync(world.StreamKey, world.Group, "stopped-consumer", ">", 10);
        Assert.Single(read);
        await Task.Delay(300, Ct);

        await ProjectionWorld.DrainAsync(projector, Ct);

        Assert.Equal(eventId2.ToString(), (await RedisState.SlotAsync(world.Redis, slotId))["eventId"]);
        Assert.False(await world.IsPendingAsync(eventId2, Ct));
        Assert.False(await world.IsPendingAsync(eventId, Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    public async Task Project_MongoDownWhenClearing_NoAckThenRetriedFromOwnHistoryAtOnce()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (slotId, eventId) = await AcceptOneAsync(world, "occupied");
        var failing = world.Projector(consumer: "projector-1", mongoConnection: UnreachableMongo);

        await Assert.ThrowsAnyAsync<Exception>(() => failing.ProjectAsync(Ct));

        Assert.Equal("occupied", (await RedisState.SlotAsync(world.Redis, slotId))["state"]);
        Assert.True(await world.IsPendingAsync(eventId, Ct));
        Assert.Equal(1, await world.PendingInGroupAsync());

        // The same consumer restarts with MongoDB back; the claim threshold (30 s) is far away.
        var restarted = world.Projector(consumer: "projector-1");
        await ProjectionWorld.DrainAsync(restarted, Ct);

        Assert.False(await world.IsPendingAsync(eventId, Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    public async Task Project_GroupDestroyedBetweenPasses_IsRecreatedAndProjects()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (slotId, _) = await AcceptOneAsync(world, "occupied");
        var projector = world.Projector();
        await ProjectionWorld.DrainAsync(projector, Ct);
        Assert.True(await world.Redis.StreamDeleteConsumerGroupAsync(world.StreamKey, world.Group));
        var (_, eventId2) = await AcceptOneAsync(world, "free", slotId);

        await ProjectionWorld.DrainAsync(projector, Ct);

        Assert.Equal("free", (await RedisState.SlotAsync(world.Redis, slotId))["state"]);
        Assert.False(await world.IsPendingAsync(eventId2, Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    public async Task Project_MalformedEntriesInBatch_ValidOnesAppliedAndAllAcknowledged()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (slotId, eventId) = await AcceptOneAsync(world, "occupied");
        var stored = Assert.Single(await world.Redis.StreamRangeAsync(world.StreamKey));
        var malformedId = Guid.CreateVersion7();
        await world.Redis.StreamDeleteAsync(world.StreamKey, [stored.Id]);
        await world.Redis.StreamAddAsync(world.StreamKey, [new NameValueEntry("garbage", "1")]);
        await world.Redis.StreamAddAsync(world.StreamKey, [new("eventId", malformedId.ToString()), new("slotId", slotId.ToString()), new("type", "parked"), new("occurredAt", "1")]);
        await world.Redis.StreamAddAsync(world.StreamKey, stored.Values);

        var result = await world.Projector().ProjectAsync(Ct);

        Assert.Equal(3, result.Read);
        Assert.Equal(2, result.Malformed);
        Assert.Equal("occupied", (await RedisState.SlotAsync(world.Redis, slotId))["state"]);
        Assert.False(await world.IsPendingAsync(eventId, Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    public async Task Project_StaleEvent_StillClearsPendingAndAcknowledges()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var now = world.Factory.Clock.GetUtcNow();
        var (slotId, newer) = await AcceptOneAsync(world, "occupied", occurredAt: now.AddMinutes(-1));
        var (_, older) = await AcceptOneAsync(world, "free", slotId, occurredAt: now.AddMinutes(-2));

        var result = await world.Projector().ProjectAsync(Ct);

        Assert.Equal(2, result.Read);
        Assert.Equal(newer.ToString(), (await RedisState.SlotAsync(world.Redis, slotId))["eventId"]);
        Assert.False(await world.IsPendingAsync(older, Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    /// <summary>Accepts one event through the API, on a new configured slot unless one is given.</summary>
    private static async Task<(Guid SlotId, Guid EventId)> AcceptOneAsync(
        ProjectionWorld world, string type, Guid? slotId = null, DateTimeOffset? occurredAt = null)
    {
        if (slotId is null)
        {
            var created = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
            await world.ConfigureAsync(created.ParkId, created.ZoneId, created.SlotId, Ct);
            world.Sensors[created.SlotId] = created.SensorId;
            slotId = created.SlotId;
        }

        using var client = world.SensorClient();
        var eventId = Guid.CreateVersion7();
        // Later calls get later instants by default, within the clock skew.
        var at = IngestionApi.Utc(occurredAt ?? DateTimeOffset.UtcNow.AddMinutes(-30).AddSeconds(world.NextSequence()));
        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, world.Sensors[slotId.Value], slotId.Value, type, at), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (slotId.Value, eventId);
    }
}
