using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Simulator;

/// <summary><see cref="ExpectedAggregatesComparisonScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class ExpectedAggregatesComparisonVmgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : ExpectedAggregatesComparisonScenarios(postgres, mongo, redis)
{
    protected override string Variant => "VMG";
}
