using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary><see cref="OccupancyAggregationScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class OccupancyAggregationTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : OccupancyAggregationScenarios(postgres, mongo, redis)
{
    protected override string Variant => "H";
}
