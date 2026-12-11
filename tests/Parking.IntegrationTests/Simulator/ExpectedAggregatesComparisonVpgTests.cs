using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Simulator;

/// <summary><see cref="ExpectedAggregatesComparisonScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class ExpectedAggregatesComparisonVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : ExpectedAggregatesComparisonScenarios(postgres, mongo, redis)
{
    protected override string Variant => "VPG";
}
