using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Application.Republishing;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// The republisher's query (F3-REPUB). Index: <c>ix_pending_received</c>, partial on
/// <c>pending: true</c>, which is why the filter states <c>pending: true</c> literally. It sorts on
/// <c>receivedAt</c> alone and pages with <c>receivedAt &gt; cursor</c>, so the plan is an index scan
/// with no in-memory SORT stage (a sort on receivedAt and _id would add one over every stale event
/// after an outage; advisor point 3). <c>RepublisherTests</c> checks the plan.
/// </summary>
internal sealed class MongoStalePendingEvents(IMongoDatabase database) : IStalePendingEvents
{
    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    public static BsonDocument Sort { get; } = new("receivedAt", 1);

    public static BsonDocument Filter(DateTime receivedBefore, DateTime? receivedAfter)
    {
        var range = new BsonDocument("$lt", receivedBefore);
        if (receivedAfter is { } after)
        {
            range.Add("$gt", after);
        }

        return new BsonDocument { { "pending", true }, { "receivedAt", range } };
    }

    public async Task<IReadOnlyList<OccupancyEvent>> ListAsync(
        DateTimeOffset receivedBefore, DateTimeOffset? receivedAfter, int limit, CancellationToken cancellationToken)
    {
        var documents = await collection
            .Find(Filter(receivedBefore.UtcDateTime, receivedAfter?.UtcDateTime))
            .Sort(Sort)
            .Limit(limit)
            .ToListAsync(cancellationToken);
        return [.. documents.Select(ToEvent)];
    }

    private static OccupancyEvent ToEvent(BsonDocument document) => new(
        Uuid(document["_id"]),
        Uuid(document["sensorId"]),
        Uuid(document["slotId"]),
        Uuid(document["parkId"]),
        Uuid(document["zoneId"]),
        document["type"].AsString,
        new DateTimeOffset(document["occurredAt"].ToUniversalTime()),
        new DateTimeOffset(document["receivedAt"].ToUniversalTime()),
        document.TryGetValue("sensorType", out var sensorType) ? sensorType.AsString : null,
        document.TryGetValue("metadata", out var metadata) ? metadata.ToJson() : null);

    private static Guid Uuid(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
