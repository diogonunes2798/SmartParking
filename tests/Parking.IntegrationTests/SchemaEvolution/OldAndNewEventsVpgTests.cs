using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.SchemaEvolution;

/// <summary><see cref="OldAndNewEventsMonolithicScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class OldAndNewEventsVpgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : OldAndNewEventsMonolithicScenarios(postgres, mongo, redis)
{
    protected override string Variant => "VPG";

    protected override (Guid EventId, string? SensorType, string? Metadata) ReadArchived(string line)
    {
        using var document = JsonDocument.Parse(line);
        var root = document.RootElement;
        return (
            root.GetProperty("eventId").GetGuid(),
            root.TryGetProperty("sensorType", out var sensorType) ? sensorType.GetString() : null,
            root.TryGetProperty("metadata", out var metadata) && metadata.ValueKind != JsonValueKind.Null ? metadata.GetRawText() : null);
    }
}
