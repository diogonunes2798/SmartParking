using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="PersonalDataScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class PersonalDataVmgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : MonolithicPersonalDataScenarios
{
    protected override Task<ApiFactory> FactoryAsync() => Task.FromResult<ApiFactory>(new VmgApiFactory(postgres, mongo, redis));

    private protected override IPersonalDataProbe ProbeOf(ApiFactory factory) =>
        new MongoPersonalDataProbe(((VmgDatabase)factory.Database).Database);
}
