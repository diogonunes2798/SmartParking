extern alias simulator;

using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Redis;
using simulator::Parking.Simulator.Generation;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// A1, A2, A3 and G3 (spec section 12) end to end in variant H: the API stores and publishes, the
/// projector applies the Lua script, removes <c>pending</c> and only then acknowledges (section 7.1).
/// </summary>
[Trait("Category", "Integration")]
public sealed class OccupancyProjectionTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "A1")]
    public async Task Project_ValidEvent_PersistedAndStateUpdated()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var eventId = Guid.CreateVersion7();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, type: "occupied"), Ct);
        await ProjectionWorld.DrainAsync(world.Projector(), Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var slot = await RedisState.SlotAsync(world.Redis, slotId);
        Assert.Equal("occupied", slot["state"]);
        Assert.Equal(eventId.ToString(), slot["eventId"]);
        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car"));
        Assert.False(await world.IsPendingAsync(eventId, Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    [Trait("Scenario", "A2")]
    public async Task Project_SameEventDeliveredManyTimes_PersistedOnceAndStateUnchanged()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var eventId = Guid.CreateVersion7();
        var body = IngestionApi.EventJson(eventId, sensorId, slotId, type: "occupied");

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var response = await IngestionApi.PostRawAsync(client, body, Ct);
            statuses.Add(response.StatusCode);
        }

        // The stream may also carry the same event more than once (a republish, an XADD after a timeout).
        var entry = Assert.Single(await world.Redis.StreamRangeAsync(world.StreamKey));
        await world.Redis.StreamAddAsync(world.StreamKey, entry.Values);
        await world.Redis.StreamAddAsync(world.StreamKey, entry.Values);
        await ProjectionWorld.DrainAsync(world.Projector(), Ct);

        Assert.Equal([HttpStatusCode.Accepted, HttpStatusCode.OK, HttpStatusCode.OK], statuses);
        Assert.Equal(1, await world.Events.CountDocumentsAsync(new BsonDocument("_id", new BsonBinaryData(eventId, GuidRepresentation.Standard)), cancellationToken: Ct));
        Assert.Equal("occupied", (await RedisState.SlotAsync(world.Redis, slotId))["state"]);
        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car"));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    [Trait("Scenario", "A3")]
    public async Task Project_EventsOutOfOrder_FinalStateIsTheLatestOccurredAt()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var slots = new List<SimulatedSlot>();
        var parks = new List<(Guid ParkId, Guid ZoneId, Guid SlotId)>();
        for (var i = 0; i < 3; i++)
        {
            var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
            await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
            slots.Add(new SimulatedSlot(slotId, sensorId));
            parks.Add((parkId, zoneId, slotId));
        }

        // Within the clock skew: 20 events per slot spread over the last day, a third delivered late.
        var start = world.Factory.Clock.GetUtcNow().AddDays(-1);
        var simulation = OccupancySimulation.Generate(
            slots, new SimulationOptions(31, start, 20, TimeSpan.FromMinutes(30), 0.2, 0.35, TimeSpan.FromMinutes(90), 0.1));
        Assert.Contains(slots, slot =>
        {
            var times = simulation.Deliveries.Where(e => e.SlotId == slot.SlotId).Select(e => e.OccurredAt).ToList();
            return times.Zip(times.Skip(1)).Any(pair => pair.Second < pair.First);
        });

        using var client = world.SensorClient();
        foreach (var line in SimulationWriter.ToNdjson(simulation.Deliveries).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var response = await IngestionApi.PostRawAsync(client, line, Ct);
            Assert.True(response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK, $"{response.StatusCode} for {line}");
        }

        await ProjectionWorld.DrainAsync(world.Projector(), Ct);

        foreach (var (parkId, zoneId, slotId) in parks)
        {
            var expected = simulation.Expected[slotId];
            var slot = await RedisState.SlotAsync(world.Redis, slotId);
            Assert.Equal(expected.State, slot["state"]);
            Assert.Equal(expected.EventId.ToString(), slot["eventId"]);
            var free = expected.State == "free" ? 1 : 0;
            Assert.Equal(free, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
            Assert.Equal(free, await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car"));
        }

        Assert.Equal(0, await world.Events.CountDocumentsAsync(new BsonDocument { { "slotId", new BsonDocument("$in", new BsonArray(slots.Select(s => new BsonBinaryData(s.SlotId, GuidRepresentation.Standard)))) }, { "pending", true } }, cancellationToken: Ct));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    [Fact]
    [Trait("Scenario", "G3")]
    public async Task Project_EveryMessageDeliveredAgain_StatesAndCountersUnchanged()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var targets = new List<(Guid ParkId, Guid ZoneId, Guid SlotId, Guid SensorId)>();
        for (var i = 0; i < 2; i++)
        {
            var created = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
            await world.ConfigureAsync(created.ParkId, created.ZoneId, created.SlotId, Ct);
            targets.Add(created);
        }

        using var client = world.SensorClient();
        var now = world.Factory.Clock.GetUtcNow();
        var offset = 0;
        foreach (var (_, _, slotId, sensorId) in targets)
        {
            foreach (var type in new[] { "occupied", "free", "occupied" })
            {
                offset++;
                using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, type, IngestionApi.Utc(now.AddMinutes(-60 + offset))), Ct);
                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            }
        }

        var projector = world.Projector();
        await ProjectionWorld.DrainAsync(projector, Ct);
        var before = await SnapshotAsync(world, targets);

        foreach (var entry in await world.Redis.StreamRangeAsync(world.StreamKey))
        {
            await world.Redis.StreamAddAsync(world.StreamKey, entry.Values);
        }

        await ProjectionWorld.DrainAsync(projector, Ct);

        Assert.Equal(before, await SnapshotAsync(world, targets));
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    private static async Task<string> SnapshotAsync(ProjectionWorld world, List<(Guid ParkId, Guid ZoneId, Guid SlotId, Guid SensorId)> targets)
    {
        var parts = new List<string>();
        foreach (var (parkId, zoneId, slotId, _) in targets)
        {
            var slot = await RedisState.SlotAsync(world.Redis, slotId);
            parts.Add(string.Join(',', slot.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key}={e.Value}")));
            parts.Add($"{await RedisState.FreeAsync(world.Redis, "park", parkId, "Car")}/{await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car")}");
        }

        return string.Join('|', parts);
    }
}
