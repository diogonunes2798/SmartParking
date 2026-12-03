using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Mongo.Analytics;

/// <summary>
/// The aggregation's reads of occupancy_events (mongodb.md: each names its index, and
/// <c>MongoOccupancyHistoryTests</c> checks the plans). The watermark scan uses <c>ix_received</c>;
/// the reads by slot use <c>ix_slot_occurred_desc</c>. The latest instant of many slots comes from one
/// aggregation, not one query per slot.
/// </summary>
internal sealed class MongoOccupancyHistory(IMongoDatabase database) : IOccupancyHistory
{
    private static readonly BsonDocument Fields = new() { { "slotId", 1 }, { "type", 1 }, { "occurredAt", 1 } };

    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    public static BsonDocument[] ReceivedSincePipeline(DateTime receivedSince, DateTime countedAfter, DateTime? boundary)
    {
        BsonValue count = boundary is { } limit
            ? new BsonDocument("$cond", new BsonArray
            {
                new BsonDocument("$and", new BsonArray
                {
                    new BsonDocument("$gt", new BsonArray { "$receivedAt", countedAfter }),
                    new BsonDocument("$lt", new BsonArray { "$occurredAt", limit }),
                }),
                1,
                0,
            })
            : 0;
        return
        [
            new BsonDocument("$match", new BsonDocument("receivedAt", new BsonDocument("$gte", receivedSince))),
            new BsonDocument("$group", new BsonDocument
            {
                { "_id", "$slotId" },
                { "earliest", new BsonDocument("$min", "$occurredAt") },
                { "before", new BsonDocument("$sum", count) },
            }),
        ];
    }

    public static BsonDocument[] LatestBeforePipeline(IReadOnlyCollection<Guid> slotIds, DateTime instant) =>
    [
        new BsonDocument("$match", new BsonDocument
        {
            { "slotId", In(slotIds) },
            { "occurredAt", new BsonDocument("$lt", instant) },
        }),
        new BsonDocument("$sort", new BsonDocument { { "slotId", 1 }, { "occurredAt", -1 } }),
        new BsonDocument("$group", new BsonDocument { { "_id", "$slotId" }, { "at", new BsonDocument("$first", "$occurredAt") } }),
    ];

    /// <summary>The events of each slot at one instant of its own; every branch uses <c>ix_slot_occurred_desc</c>.</summary>
    public static BsonDocument AtInstantsFilter(IReadOnlyCollection<(BsonValue SlotId, BsonValue At)> instants) =>
        new("$or", new BsonArray(instants.Select(instant =>
            new BsonDocument { { "slotId", instant.SlotId }, { "occurredAt", instant.At } })));

    public static BsonDocument BetweenFilter(IReadOnlyCollection<Guid> slotIds, DateTime from, DateTime to) => new()
    {
        { "slotId", In(slotIds) },
        { "occurredAt", new BsonDocument { { "$gte", from }, { "$lt", to } } },
    };

    public async Task<IReadOnlyList<ReceivedSlotEvents>> ReceivedSinceAsync(
        DateTimeOffset receivedSince, DateTimeOffset countedAfter, DateTimeOffset? boundary, CancellationToken cancellationToken)
    {
        var groups = await AggregateAsync(
            ReceivedSincePipeline(receivedSince.UtcDateTime, countedAfter.UtcDateTime, boundary?.UtcDateTime), cancellationToken);
        return [.. groups.Select(group => new ReceivedSlotEvents(Uuid(group["_id"]), Instant(group["earliest"]), group["before"].ToInt64()))];
    }

    public async Task<IReadOnlyList<SlotStateEvent>> LatestBeforeAsync(
        IReadOnlyCollection<Guid> slotIds, DateTimeOffset instant, CancellationToken cancellationToken)
    {
        var latest = await AggregateAsync(LatestBeforePipeline(slotIds, instant.UtcDateTime), cancellationToken);
        var events = new List<SlotStateEvent>(latest.Count);

        // All the events of each slot at its latest instant, so the caller's order settles ties.
        foreach (var batch in latest.Chunk(500))
        {
            var filter = AtInstantsFilter([.. batch.Select(group => (group["_id"], group["at"]))]);
            events.AddRange(await FindAsync(filter, cancellationToken));
        }

        return events;
    }

    public async Task<IReadOnlyList<SlotStateEvent>> BetweenAsync(
        IReadOnlyCollection<Guid> slotIds, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken) =>
        await FindAsync(BetweenFilter(slotIds, from.UtcDateTime, until.UtcDateTime), cancellationToken);

    private async Task<List<BsonDocument>> AggregateAsync(BsonDocument[] pipeline, CancellationToken cancellationToken)
    {
        PipelineDefinition<BsonDocument, BsonDocument> definition = pipeline;
        using var cursor = await collection.AggregateAsync(definition, new AggregateOptions { AllowDiskUse = true }, cancellationToken);
        return await cursor.ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Maps each cursor batch as it arrives: only one batch of documents is alive at a time. A whole
    /// chunk of documents does not fit in the memory of the worker (F5-7d-MEM).
    /// </summary>
    private async Task<List<SlotStateEvent>> FindAsync(BsonDocument filter, CancellationToken cancellationToken)
    {
        using var cursor = await collection.Find(filter).Project(Fields).ToCursorAsync(cancellationToken);
        var events = new List<SlotStateEvent>();
        while (await cursor.MoveNextAsync(cancellationToken))
        {
            events.AddRange(cursor.Current.Select(Event));
        }

        return events;
    }

    private static SlotStateEvent Event(BsonDocument document) =>
        new(Uuid(document["slotId"]), Uuid(document["_id"]), document["type"].AsString == "occupied", Instant(document["occurredAt"]));

    private static BsonDocument In(IReadOnlyCollection<Guid> ids) =>
        new("$in", new BsonArray(ids.Select(id => new BsonBinaryData(id, GuidRepresentation.Standard))));

    private static Guid Uuid(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);

    private static DateTimeOffset Instant(BsonValue value) => new(value.ToUniversalTime());
}
