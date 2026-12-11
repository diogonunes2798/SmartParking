using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Nearby;

/// <summary><see cref="NearbyParksScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class NearbyParksVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : MonolithicNearbyParksScenarios
{
    protected override async Task<ApiFactory> FactoryAsync()
    {
        var factory = new VpgApiFactory(postgres, mongo, redis);
        await factory.InitializeAsync();
        return factory;
    }
}
