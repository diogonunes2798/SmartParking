using MongoDB.Bson;
using MongoDB.Bson.IO;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.SchemaEvolution;

/// <summary><see cref="OldAndNewEventsMonolithicScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class OldAndNewEventsVmgTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : OldAndNewEventsMonolithicScenarios(postgres, mongo, redis)
{
    protected override string Variant => "VMG";

    // As in H, a line is the stored document in extended JSON.
    protected override (Guid EventId, string? SensorType, string? Metadata) ReadArchived(string line)
    {
        var document = BsonDocument.Parse(line);
        return (
            document["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard),
            document.Contains("sensorType") ? document["sensorType"].AsString : null,
            document.Contains("metadata")
                ? document["metadata"].AsBsonDocument.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson })
                : null);
    }
}
