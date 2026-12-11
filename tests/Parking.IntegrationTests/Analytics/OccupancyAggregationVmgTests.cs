using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary><see cref="OccupancyAggregationScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class OccupancyAggregationVmgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : OccupancyAggregationScenarios(postgres, mongo, redis)
{
    protected override string Variant => "VMG";
}
