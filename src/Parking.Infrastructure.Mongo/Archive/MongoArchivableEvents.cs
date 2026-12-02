using System.Runtime.CompilerServices;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using Parking.Application.Lifecycle;
using Parking.Infrastructure.Mongo.Analytics;

namespace Parking.Infrastructure.Mongo.Archive;

/// <summary>
/// The lifecycle's reads and its one write on occupancy_events (F4-LIFE). The anchors come from the
/// aggregation's latest-instant pipeline; the selection has one branch per slot, strictly older than
/// the anchor, on <c>ix_slot_occurred_desc</c> (plan test). Lines are canonical Extended JSON, which
/// keeps every BSON type. Only <c>expireAt</c> is ever written (mongodb.md).
/// </summary>
internal sealed class MongoArchivableEvents(IMongoDatabase database) : IArchivableEvents
{
    /// <summary>
    /// Hinted: the conditions common to every branch (`receivedAt`, `expireAt`) would otherwise lead
    /// the planner to <c>ix_received</c> or the TTL index, which on real data is nearly everything.
    /// </summary>
    public const string SelectIndex = "ix_slot_occurred_desc";

    private const int SlotsPerQuery = 500;

    private static readonly JsonWriterSettings Canonical = new() { OutputMode = JsonOutputMode.CanonicalExtendedJson };

    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    /// <summary><c>expireAt: null</c> matches a missing field; <c>pending</c> is removed once applied (F3-PROJ).</summary>
    public static BsonDocument SelectFilter(IReadOnlyCollection<(BsonValue SlotId, BsonValue Anchor)> anchors, DateTime receivedBefore) =>
        new("$or", new BsonArray(anchors.Select(anchor => new BsonDocument
        {
            { "slotId", anchor.SlotId },
            { "occurredAt", new BsonDocument("$lt", anchor.Anchor) },
            { "expireAt", BsonNull.Value },
            { "pending", new BsonDocument("$ne", true) },
            { "receivedAt", new BsonDocument("$lt", receivedBefore) },
        })));

    public async IAsyncEnumerable<IReadOnlyList<ArchivableEvent>> SelectAsync(
        IReadOnlyCollection<Guid> slotIds,
        DateTimeOffset occurredBefore,
        DateTimeOffset receivedBefore,
        int batchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var batch = new List<ArchivableEvent>(batchSize);
        foreach (var slots in slotIds.Chunk(SlotsPerQuery))
        {
            // Every anchor is strictly older than the boundary, so nothing at or after it is selected.
            PipelineDefinition<BsonDocument, BsonDocument> latest = MongoOccupancyHistory.LatestBeforePipeline(slots, occurredBefore.UtcDateTime);
            using var anchorCursor = await collection.AggregateAsync(latest, cancellationToken: cancellationToken);
            var anchors = (await anchorCursor.ToListAsync(cancellationToken)).Select(group => (group["_id"], group["at"])).ToList();
            if (anchors.Count == 0)
            {
                continue;
            }

            using var cursor = await collection
                .Find(SelectFilter(anchors, receivedBefore.UtcDateTime), new FindOptions { BatchSize = batchSize, Hint = SelectIndex })
                .ToCursorAsync(cancellationToken);
            while (await cursor.MoveNextAsync(cancellationToken))
            {
                foreach (var document in cursor.Current)
                {
                    batch.Add(new ArchivableEvent(
                        document["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard), document.ToJson(Canonical)));
                    if (batch.Count == batchSize)
                    {
                        yield return batch;
                        batch = new List<ArchivableEvent>(batchSize);
                    }
                }
            }
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    public async Task<long> MarkExpiredAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventIds);
        if (eventIds.Count == 0)
        {
            return 0;
        }

        var filter = new BsonDocument
        {
            { "_id", new BsonDocument("$in", new BsonArray(eventIds.Select(id => new BsonBinaryData(id, GuidRepresentation.Standard)))) },
            { "expireAt", BsonNull.Value },
        };
        // The one documented exception to the injected clock: the TTL monitor only knows the real one.
        var expireAt = TimeProvider.System.GetUtcNow().UtcDateTime;
        var result = await collection.UpdateManyAsync(
            filter, new BsonDocument("$set", new BsonDocument("expireAt", expireAt)), cancellationToken: cancellationToken);
        return result.ModifiedCount;
    }
}
