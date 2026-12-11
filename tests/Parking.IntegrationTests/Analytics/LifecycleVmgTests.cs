using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Parking.Application.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary><see cref="LifecycleScenarios"/> in variant V-MG, which marks for the TTL as H does, without a pending state.</summary>
[Trait("Category", "Integration")]
public sealed class LifecycleVmgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : LifecycleScenarios
{
    public override async Task<LifecycleWorld> CreateAsync(int slots = 1, bool enabled = true, Action<IServiceCollection>? configure = null) =>
        await CreateMongoAsync(slots, enabled, configure);

    [Fact]
    public async Task Run_NotYetAggregatedEvents_AreLeftAlone()
    {
        await using var world = await CreateAsync();
        var slot = world.Slots[0];
        var aggregated = await world.EventAsync(slot, "occupied", Old(20));
        await world.EventAsync(slot, "occupied", Old(28));
        await world.AggregateAsync();
        // Received after the aggregation: its hour has not been computed with it.
        var unaggregated = await world.EventAsync(slot, "free", Old(22));

        await world.Lifecycle.RunAsync(Ct);

        Assert.Equal([aggregated], await world.ExpiringAsync());
        Assert.True(await world.IsKeptAsync(unaggregated));
        await world.AssertExpiringOnlyIfArchivedAsync();
    }

    [Fact]
    public async Task Run_Archive_KeepsEveryFieldAndType()
    {
        await using var world = await CreateMongoAsync();
        var slot = world.Slots[0];
        var id = Guid.CreateVersion7();
        await world.Services.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            new OccupancyEvent(
                id, Guid.CreateVersion7(), slot, world.ParkId, world.ZoneId, "occupied", Old(20).AddMilliseconds(123),
                world.UtcNow, "multi-v2", """{"i":1,"l":5000000000,"d":1.0,"s":"ção","b":true,"n":null,"a":[1,{"x":2.5}]}"""),
            Ct);
        await world.EventAsync(slot, "free", Old(28));
        await world.AggregateAsync();
        var stored = await world.DocumentAsync(id);

        await world.Lifecycle.RunAsync(Ct);

        var batch = Assert.Single(await world.BatchesAsync());
        Assert.Equal(stored, BsonDocument.Parse(Assert.Single(world.ReadLines(batch.File, out _))));
    }

    protected override async Task AssertMarkedAsync(LifecycleWorld world, Guid[] expiring, Guid[] kept, DateTime markedAfter)
    {
        var events = (MongoLifecycleWorld)world;
        // expireAt follows the real clock, which the TTL monitor uses, not the simulated one (2027).
        var expireAt = (await events.DocumentAsync(expiring[0]))["expireAt"].ToUniversalTime();
        Assert.InRange(expireAt, markedAfter.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
        foreach (var id in kept)
        {
            Assert.False((await events.DocumentAsync(id)).Contains("expireAt"));
        }
    }

    private Task<MongoLifecycleWorld> CreateMongoAsync(int slots = 1, bool enabled = true, Action<IServiceCollection>? configure = null) =>
        MongoLifecycleWorld.CreateAsync(postgres, mongo, redis, slots, enabled, configure, variant: "VMG");
}
