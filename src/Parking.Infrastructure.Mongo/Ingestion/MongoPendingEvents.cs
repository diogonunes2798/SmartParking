using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Projection;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// Removes <c>pending</c> from applied events with one <c>$unset</c> for the batch, with the
/// database's write concern (majority, journaled), so the mark that keeps the republisher away is
/// durable before the message is acknowledged. Only <c>pending</c> changes (mongodb.md). After
/// this, "not pending" is <c>pending: {$exists: false}</c>: the archive eligibility query of F4
/// must use that form (or <c>$ne: true</c>), never <c>pending: false</c> (F3-PROJ).
/// </summary>
internal sealed class MongoPendingEvents(IMongoDatabase database) : IPendingEvents
{
    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    public async Task ClearAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventIds);
        if (eventIds.Count == 0)
        {
            return;
        }

        var filter = new BsonDocument
        {
            { "_id", new BsonDocument("$in", new BsonArray(eventIds.Select(id => new BsonBinaryData(id, GuidRepresentation.Standard)))) },
            { "pending", true },
        };
        await collection.UpdateManyAsync(filter, new BsonDocument("$unset", new BsonDocument("pending", string.Empty)), cancellationToken: cancellationToken);
    }
}
