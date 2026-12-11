using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Nearby;

/// <summary><see cref="NearbyParksScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class NearbyParksVmgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : MonolithicNearbyParksScenarios
{
    protected override Task<ApiFactory> FactoryAsync() => Task.FromResult<ApiFactory>(new VmgApiFactory(postgres, mongo, redis));
}
