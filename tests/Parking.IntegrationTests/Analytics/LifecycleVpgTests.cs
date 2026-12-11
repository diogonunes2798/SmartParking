using Microsoft.Extensions.DependencyInjection;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary><see cref="LifecycleScenarios"/> in variant V-PG, where what was archived is deleted and cannot come back.</summary>
[Trait("Category", "Integration")]
public sealed class LifecycleVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : LifecycleScenarios
{
    public override async Task<LifecycleWorld> CreateAsync(int slots = 1, bool enabled = true, Action<IServiceCollection>? configure = null) =>
        await PostgresLifecycleWorld.CreateAsync(postgres, mongo, redis, slots, enabled, configure);

    protected override async Task AssertMarkedAsync(LifecycleWorld world, Guid[] expiring, Guid[] kept, DateTime markedAfter)
    {
        foreach (var id in kept)
        {
            Assert.True(await world.IsKeptAsync(id));
        }
    }
}
