using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Simulator;

/// <summary><see cref="ExpectedAggregatesComparisonScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class ExpectedAggregatesComparisonTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : ExpectedAggregatesComparisonScenarios(postgres, mongo, redis)
{
    protected override string Variant => "H";
}
