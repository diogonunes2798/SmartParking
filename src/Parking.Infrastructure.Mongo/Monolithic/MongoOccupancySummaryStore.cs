using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// V-MG: <c>occupancy_{hour,day,week,month}</c> and <c>aggregation_state</c>, written in one transaction as
/// the relational variants do. The higher levels are summed from the level below and upserted:
/// <c>$merge</c> is not allowed in a transaction.
/// </summary>
internal sealed class MongoOccupancySummaryStore(IMongoDatabase database, MongoSettings settings) : IOccupancySummaryStore
{
    private static readonly BsonInt32 StateId = new(1);

    private IMongoCollection<BsonDocument> State => database.GetCollection<BsonDocument>(MonolithicCollections.AggregationState);

    public async Task<AggregationState?> GetStateAsync(CancellationToken cancellationToken)
    {
        var state = await State.Find(new BsonDocument("_id", StateId)).FirstOrDefaultAsync(cancellationToken);
        return state is null
            ? null
            : new AggregationState(
                Instant(state["aggregatedFrom"]),
                Instant(state["aggregatedUntil"]),
                Instant(state["receivedWatermark"]),
                state.TryGetValue("archivedBefore", out var archived) && !archived.IsBsonNull ? Instant(archived) : null);
    }

    public async Task SaveAsync(IReadOnlyCollection<OccupancyHour> hours, AggregationState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hours);
        ArgumentNullException.ThrowIfNull(state);

        using var session = await database.Client.StartSessionAsync(cancellationToken: cancellationToken);
        await session.WithTransactionAsync(
            async (transaction, ct) =>
            {
                if (hours.Count > 0)
                {
                    await WriteHoursAsync(transaction, hours, ct);
                    var slots = new BsonArray(hours.Select(hour => hour.SlotId).Distinct().Select(MongoFilters.Uuid));
                    var first = hours.Min(hour => hour.PeriodStart);
                    var last = hours.Max(hour => hour.PeriodStart);
                    await RollUpAsync(transaction, "day", "hour", slots, first, last, ct);
                    await RollUpAsync(transaction, "week", "day", slots, first, last, ct);
                    await RollUpAsync(transaction, "month", "day", slots, first, last, ct);
                }

                await State.UpdateOneAsync(
                    transaction,
                    new BsonDocument("_id", StateId),
                    new BsonDocument("$set", new BsonDocument
                    {
                        { "aggregatedFrom", state.From.UtcDateTime },
                        { "aggregatedUntil", state.Until.UtcDateTime },
                        { "receivedWatermark", state.ReceivedWatermark.UtcDateTime },
                    }),
                    new UpdateOptions { IsUpsert = true },
                    ct);
                return true;
            },
            new TransactionOptions(writeConcern: settings.WriteConcern.ToWriteConcern()),
            cancellationToken);
    }

    public async Task<DateTimeOffset> AdvanceArchivedBoundaryAsync(DateTimeOffset boundary, CancellationToken cancellationToken)
    {
        // $max sets a boundary never set, and never moves one back.
        var state = await State.FindOneAndUpdateAsync(
            new BsonDocument("_id", StateId),
            new BsonDocument("$max", new BsonDocument("archivedBefore", boundary.UtcDateTime)),
            new FindOneAndUpdateOptions<BsonDocument> { ReturnDocument = ReturnDocument.After },
            cancellationToken);
        return state is null
            ? throw new InvalidOperationException("The archived boundary cannot be set before the first aggregation.")
            : Instant(state["archivedBefore"]);
    }

    private static DateTimeOffset Instant(BsonValue value) => new(value.ToUniversalTime(), TimeSpan.Zero);

    private static Decimal128 Seconds(long milliseconds) => new(milliseconds / 1000m);

    /// <summary>An existing hour keeps its dimensions; one is created only where the aggregation says it may.</summary>
    private async Task WriteHoursAsync(IClientSessionHandle session, IReadOnlyCollection<OccupancyHour> hours, CancellationToken cancellationToken)
    {
        var writes = hours.Select(hour =>
        {
            var key = new BsonDocument { { "periodStart", hour.PeriodStart.UtcDateTime }, { "slotId", MongoFilters.Uuid(hour.SlotId) } };
            var update = new BsonDocument("$set", new BsonDocument
            {
                { "occupiedSeconds", Seconds(hour.OccupiedMilliseconds) },
                { "availableSeconds", Seconds(hour.AvailableMilliseconds) },
                { "transitions", hour.Transitions },
            });
            if (hour.CanCreate)
            {
                update.Add("$setOnInsert", new BsonDocument
                {
                    { "periodStart", hour.PeriodStart.UtcDateTime },
                    { "slotId", MongoFilters.Uuid(hour.SlotId) },
                    { "parkId", MongoFilters.Uuid(hour.ParkId) },
                    { "zoneId", MongoFilters.Uuid(hour.ZoneId) },
                    { "vehicleType", hour.VehicleType.ToString() },
                });
            }

            return (WriteModel<BsonDocument>)new UpdateOneModel<BsonDocument>(new BsonDocument("_id", key), update) { IsUpsert = hour.CanCreate };
        }).ToList();
        await database.GetCollection<BsonDocument>(MonolithicCollections.Occupancy("hour"))
            .BulkWriteAsync(session, writes, cancellationToken: cancellationToken);
    }

    private async Task RollUpAsync(
        IClientSessionHandle session,
        string level,
        string source,
        BsonArray slots,
        DateTimeOffset first,
        DateTimeOffset last,
        CancellationToken cancellationToken)
    {
        var from = PeriodStarts.Of(level, first);
        var to = PeriodStarts.Next(level, PeriodStarts.Of(level, last));
        var truncate = new BsonDocument { { "date", "$periodStart" }, { "unit", level }, { "startOfWeek", "monday" } };
        var pipeline = new[]
        {
            // By the index (slotId, periodStart) of the source level.
            new BsonDocument("$match", new BsonDocument
            {
                { "slotId", new BsonDocument("$in", slots) },
                { "periodStart", new BsonDocument { { "$gte", from }, { "$lt", to } } },
            }),
            new BsonDocument("$group", new BsonDocument
            {
                {
                    "_id", new BsonDocument
                    {
                        { "periodStart", new BsonDocument("$dateTrunc", truncate) },
                        { "slotId", "$slotId" },
                        { "parkId", "$parkId" },
                        { "zoneId", "$zoneId" },
                        { "vehicleType", "$vehicleType" },
                    }
                },
                { "occupiedSeconds", new BsonDocument("$sum", "$occupiedSeconds") },
                { "availableSeconds", new BsonDocument("$sum", "$availableSeconds") },
                { "transitions", new BsonDocument("$sum", "$transitions") },
            }),
        };
        var sums = await (await database.GetCollection<BsonDocument>(MonolithicCollections.Occupancy(source))
                .AggregateAsync<BsonDocument>(session, pipeline, cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);
        if (sums.Count == 0)
        {
            return;
        }

        var writes = sums.Select(sum =>
        {
            var key = sum["_id"].AsBsonDocument;
            var document = new BsonDocument("_id", key).Merge(key);
            document.Add("occupiedSeconds", sum["occupiedSeconds"]);
            document.Add("availableSeconds", sum["availableSeconds"]);
            document.Add("transitions", sum["transitions"]);
            return (WriteModel<BsonDocument>)new ReplaceOneModel<BsonDocument>(new BsonDocument("_id", key), document) { IsUpsert = true };
        }).ToList();
        await database.GetCollection<BsonDocument>(MonolithicCollections.Occupancy(level))
            .BulkWriteAsync(session, writes, cancellationToken: cancellationToken);
    }
}
