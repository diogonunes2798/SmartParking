using Parking.Application.DomainProjection;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Postgres.Repositories;
using Parking.IntegrationTests.Redis;
using StackExchange.Redis;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// The configuration projector (spec section 7.2, step 3; F3-DOMAIN): <c>parks.changed</c> and
/// <c>slots.changed</c> reach Redis through the Lua script (Q14); every message it consumes, applied
/// or ignored, is recorded in the inbox before it is acknowledged.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class ConfigurationProjectorTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Project_ParkAndSlotChanged_AppliedToRedisAndRecordedInInbox()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var (parkId, zoneId, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var park = DomainWorld.Park(parkId, 1, zoneId, world.Clock.GetUtcNow());
        var slot = DomainWorld.Slot(slotId, parkId, zoneId, 1, true, world.Clock.GetUtcNow());
        await world.EnqueueAsync(Ct, park, slot);
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);

        var hash = (await world.Redis.HashGetAllAsync($"park:{parkId}")).ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
        Assert.Equal(zoneId.ToString(), hash["zoneId"]);
        Assert.Equal("Garage", hash["type"]);
        var slotHash = await RedisState.SlotAsync(world.Redis, slotId);
        Assert.Equal(parkId.ToString(), slotHash["parkId"]);
        Assert.Equal("Car", slotHash["vehicleType"]);
        Assert.Equal("1", slotHash["active"]);
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car"));
        Assert.Equivalent(new[] { park.EventId, slot.EventId }, await world.InboxAsync("configuration", Ct));
        Assert.Equal(0, await world.StreamPendingAsync());
    }

    [Fact]
    public async Task Project_ParkZoneChange_MovesTheZoneCountersOfItsSlots()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var (parkId, oldZone, newZone, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var now = world.Clock.GetUtcNow();
        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 1, oldZone, now), DomainWorld.Slot(slotId, parkId, oldZone, 1, true, now));
        await world.PublishAsync(Ct);
        await world.DrainProjectorAsync(Ct);
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "zone", oldZone, "Car"));

        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 2, newZone, now.AddSeconds(1)));
        await world.PublishAsync(Ct);
        await world.DrainProjectorAsync(Ct);

        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "zone", oldZone, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "zone", newZone, "Car"));
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
    }

    [Fact]
    public async Task Project_SlotDeactivated_RemovesItFromTheCounters()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var (parkId, zoneId, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var now = world.Clock.GetUtcNow();
        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 1, zoneId, now), DomainWorld.Slot(slotId, parkId, zoneId, 1, true, now));
        await world.EnqueueAsync(Ct, DomainWorld.Slot(slotId, parkId, zoneId, 2, false, now.AddSeconds(1)));
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);

        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(0, await RedisState.FreeAsync(world.Redis, "zone", zoneId, "Car"));
    }

    [Fact]
    public async Task Project_IgnoredAndUnknownTypes_AreRecordedInInboxWithoutTouchingRedis()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var probe = new ProbeChanged(Guid.CreateVersion7(), world.Clock.GetUtcNow(), Guid.CreateVersion7());
        await world.EnqueueAsync(Ct, probe);
        await world.PublishAsync(Ct);

        var result = await world.Projector.ProjectAsync(Ct);

        Assert.Equal(1, result.Read);
        Assert.Equal([probe.EventId], await world.InboxAsync("configuration", Ct));
        Assert.Equal(0, await world.StreamPendingAsync());
    }

    [Fact]
    public async Task Project_EveryMessageDeliveredAgain_InboxHasOneRowEachAndStateIsUnchanged()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var (parkId, zoneId, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var now = world.Clock.GetUtcNow();
        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 1, zoneId, now), DomainWorld.Slot(slotId, parkId, zoneId, 1, true, now));
        await world.PublishAsync(Ct);
        await world.DrainProjectorAsync(Ct);
        var inbox = await world.InboxAsync("configuration", Ct);

        foreach (var entry in await world.Redis.StreamRangeAsync(world.DomainStream))
        {
            await world.Redis.StreamAddAsync(world.DomainStream, entry.Values);
        }

        await world.DrainProjectorAsync(Ct);

        Assert.Equivalent(inbox, await world.InboxAsync("configuration", Ct));
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(0, await world.StreamPendingAsync());
    }

    [Fact]
    public async Task Project_UnreadablePayloadOfKnownType_IsRecordedAndLaterMessagesStillApply()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var bad = Guid.CreateVersion7();
        await world.Redis.StreamAddAsync(world.DomainStream, [new("messageId", bad.ToString()), new("type", "slots.changed"), new("payload", "{\"slotId\":"), new("occurredAt", "2027-01-04T09:00:00.0000000+00:00")]);
        var (parkId, zoneId, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var now = world.Clock.GetUtcNow();
        var good = DomainWorld.Park(parkId, 1, zoneId, now);
        await world.EnqueueAsync(Ct, good, DomainWorld.Slot(slotId, parkId, zoneId, 1, true, now));
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);

        // The bad payload is in the outbox row itself: recorded, or the reconciler would resend it forever.
        Assert.Contains(bad, await world.InboxAsync("configuration", Ct));
        Assert.Equal(1, await RedisState.FreeAsync(world.Redis, "park", parkId, "Car"));
        Assert.Equal(0, await world.StreamPendingAsync());
    }

    [Fact]
    public async Task Project_EnvelopeWithoutMessageId_IsAcknowledgedWithoutInboxRow()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        await world.Redis.StreamAddAsync(world.DomainStream, [new NameValueEntry("garbage", "1")]);

        var result = await world.Projector.ProjectAsync(Ct);

        Assert.Equal(1, result.Read);
        Assert.Equal(1, result.Malformed);
        Assert.Empty(await world.InboxAsync("configuration", Ct));
        Assert.Equal(0, await world.StreamPendingAsync());
    }

    [Fact]
    public async Task Project_GroupDestroyedBetweenPasses_IsRecreatedAndProjects()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        await world.DrainProjectorAsync(Ct);
        Assert.True(await world.Redis.StreamDeleteConsumerGroupAsync(world.DomainStream, "configuration"));
        var (parkId, zoneId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 1, zoneId, world.Clock.GetUtcNow()));
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);

        Assert.True(await world.Redis.KeyExistsAsync($"park:{parkId}"));
        Assert.Equal(0, await world.StreamPendingAsync());
    }
}
