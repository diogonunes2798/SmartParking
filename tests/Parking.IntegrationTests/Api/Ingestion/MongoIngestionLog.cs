using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>Variant H: occupancy_events and rejected_events in MongoDB, and the Redis state and stream.</summary>
internal sealed class MongoIngestionLog(MongoFixture mongo, RedisFixture redis) : IIngestionLog
{
    public async Task<LoggedEvent?> FindAsync(Guid eventId, CancellationToken ct)
    {
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        return stored is null
            ? null
            : new LoggedEvent(
                Id(stored["sensorId"]),
                Id(stored["slotId"]),
                Id(stored["parkId"]),
                Id(stored["zoneId"]),
                stored["type"].AsString,
                stored["occurredAt"].ToUniversalTime(),
                stored["receivedAt"].ToUniversalTime(),
                stored.Contains("sensorType") ? stored["sensorType"].AsString : null,
                stored.Contains("metadata")
                    ? stored["metadata"].AsBsonDocument.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson })
                    : null);
    }

    public Task<long> CountAsync(Guid eventId, CancellationToken ct) =>
        IngestionApi.Collection(mongo, "occupancy_events")
            .CountDocumentsAsync(new BsonDocument("_id", new BsonBinaryData(eventId, GuidRepresentation.Standard)), cancellationToken: ct);

    public async Task<IReadOnlyList<LoggedRejection>> RejectionsAsync(string bodyStart, CancellationToken ct)
    {
        var filter = new BsonDocument("body", new BsonRegularExpression("^" + Regex.Escape(bodyStart)));
        var documents = await IngestionApi.Collection(mongo, "rejected_events").Find(filter).ToListAsync(ct);
        return [.. documents.Select(document => new LoggedRejection(
            document["code"].AsString,
            document.Contains("errors") ? [.. document["errors"].AsBsonDocument.Names] : [],
            document["body"].AsString,
            document["bodyLength"].ToInt64(),
            document["truncated"].AsBoolean,
            document.Contains("receivedAt")))];
    }

    public async Task<bool> TouchedStateAsync(Guid eventId, Guid slotId, CancellationToken ct)
    {
        var db = redis.Connection.GetDatabase();
        if (await db.KeyExistsAsync($"slot:{slotId}"))
        {
            return true;
        }

        var entries = await db.StreamRangeAsync("stream:occupancy");
        return entries.Any(entry => entry.Values.Any(v => v.Value.ToString().Contains(eventId.ToString(), StringComparison.Ordinal)));
    }

    private static Guid Id(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
