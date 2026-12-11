using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>Variant V-MG: the event log, the rejected messages and the slot state, all in MongoDB.</summary>
internal sealed class MonolithicIngestionLog(VmgDatabase database) : IIngestionLog
{
    public async Task<LoggedEvent?> FindAsync(Guid eventId, CancellationToken ct)
    {
        var stored = await database.Collection("occupancy_events").Find(By(eventId)).FirstOrDefaultAsync(ct);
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
        database.Collection("occupancy_events").CountDocumentsAsync(By(eventId), cancellationToken: ct);

    public async Task<IReadOnlyList<LoggedRejection>> RejectionsAsync(string bodyStart, CancellationToken ct)
    {
        var filter = new BsonDocument("body", new BsonRegularExpression("^" + Regex.Escape(bodyStart)));
        var documents = await database.Collection("rejected_events").Find(filter).ToListAsync(ct);
        return [.. documents.Select(document => new LoggedRejection(
            document["code"].AsString,
            document.Contains("errors") ? [.. document["errors"].AsBsonDocument.Names] : [],
            document["body"].AsString,
            document["bodyLength"].ToInt64(),
            document["truncated"].AsBoolean,
            document.Contains("receivedAt")))];
    }

    public async Task<bool> TouchedStateAsync(Guid eventId, Guid slotId, CancellationToken ct) =>
        await database.Collection("slot_state").CountDocumentsAsync(By(slotId), cancellationToken: ct) > 0;

    private static BsonDocument By(Guid id) => new("_id", new BsonBinaryData(id, GuidRepresentation.Standard));

    private static Guid Id(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
