using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// One unordered <c>insertMany</c> per call, with the database's write concern (majority, journaled).
/// The documents are those of <see cref="MongoOccupancyEventStore"/> without <c>pending</c>.
/// </summary>
internal sealed class MongoOccupancyHistoryImport(IMongoDatabase database) : IOccupancyHistoryImport
{
    private static readonly InsertManyOptions Unordered = new() { IsOrdered = false };

    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    public Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        return events.Count == 0
            ? Task.CompletedTask
            : collection.InsertManyAsync(
                events.Select(occupancyEvent => MongoOccupancyEventStore.ToDocument(occupancyEvent, pending: false)),
                Unordered,
                cancellationToken);
    }
}
