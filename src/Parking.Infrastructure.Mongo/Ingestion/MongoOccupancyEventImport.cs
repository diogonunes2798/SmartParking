using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// One unordered <c>insertMany</c> per batch into occupancy_events, with the database's write
/// concern (majority, journaled) and without <c>pending</c>: the republisher never sees a history.
/// A duplicate key or any other write error throws.
/// </summary>
internal sealed class MongoOccupancyEventImport(IMongoDatabase database) : IOccupancyEventImport
{
    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    public async Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return;
        }

        await collection.InsertManyAsync(
            events.Select(OccupancyEventDocument.From), new InsertManyOptions { IsOrdered = false }, cancellationToken);
    }
}
