using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Infrastructure.Mongo.Ingestion;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// V-MG: a history loads with one insert per batch and, in the same transaction, the state of each of its
/// slots, by the ordering rules of an event received (there is no rebuild to compute it later). An event
/// already stored, or any other failure, throws and keeps nothing of the batch.
/// </summary>
internal sealed class MongoMonolithicEventImport(IMongoDatabase database, MongoSettings settings) : IOccupancyEventImport
{
    private readonly IMongoCollection<BsonDocument> events = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);
    private readonly IMongoCollection<BsonDocument> states = database.GetCollection<BsonDocument>(MonolithicCollections.SlotState);

    /// <summary>Reads at most one document; no index is needed.</summary>
    public async Task<bool> IsEmptyAsync(CancellationToken cancellationToken) =>
        !await events.Find(FilterDefinition<BsonDocument>.Empty).Limit(1).AnyAsync(cancellationToken);

    public async Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return;
        }

        var latest = events
            .GroupBy(imported => imported.SlotId)
            .Select(slot => slot.OrderBy(imported => imported.OccurredAt).ThenBy(imported => imported.EventId.ToString(), StringComparer.Ordinal).Last())
            .Select(imported => (WriteModel<BsonDocument>)new UpdateOneModel<BsonDocument>(
                MongoFilters.By("_id", imported.SlotId),
                SlotStateUpdate.For(imported, OccupancyEventDocument.From(imported)["occurredAt"].ToUniversalTime()))
            { IsUpsert = true })
            .ToList();

        using var session = await database.Client.StartSessionAsync(cancellationToken: cancellationToken);
        session.StartTransaction(new TransactionOptions(writeConcern: settings.WriteConcern.ToWriteConcern()));
        await this.events.InsertManyAsync(session, events.Select(OccupancyEventDocument.From), cancellationToken: cancellationToken);
        await states.BulkWriteAsync(session, latest, cancellationToken: cancellationToken);
        await session.CommitTransactionAsync(cancellationToken);
    }
}
