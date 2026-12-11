using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Security;

/// <summary><see cref="PersonalDataScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class PersonalDataVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : MonolithicPersonalDataScenarios
{
    protected override async Task<ApiFactory> FactoryAsync()
    {
        var factory = new VpgApiFactory(postgres, mongo, redis);
        await factory.InitializeAsync();
        return factory;
    }

    private protected override IPersonalDataProbe ProbeOf(ApiFactory factory) =>
        new PostgresPersonalDataProbe(((IRelationalTestDatabase)factory.Database).DataSource);
}
