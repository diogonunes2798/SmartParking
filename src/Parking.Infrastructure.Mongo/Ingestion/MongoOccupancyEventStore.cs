using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// Inserts an accepted event into occupancy_events (spec section 6.2) with the database's write
/// concern (<c>w: majority</c>, <c>j: true</c>, <c>wtimeout</c>; see <see cref="MongoSettings"/>):
/// <c>_id</c> is the eventId, ids are standard UUIDs, <c>pending: true</c> until the projector
/// applies it, and no <c>expireAt</c> on insert (mongodb.md: set only by the archive).
/// A duplicate key is answered as a duplicate only once a majority read finds the event: the
/// document it collided with may come from a write that has not reached a majority yet (F3-PLAN,
/// failure case 5); MongoDB's documentation gives no guarantee either way. Any other failure,
/// including a write concern error, is <see cref="AppendOutcome.Unavailable"/>, never accepted.
/// </summary>
internal sealed partial class MongoOccupancyEventStore(IMongoDatabase database, ILogger<MongoOccupancyEventStore> logger) : IOccupancyEventStore
{
    private readonly IMongoCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);

    public async Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        try
        {
            var document = OccupancyEventDocument.From(occupancyEvent);
            document.Add("pending", true);
            await collection.InsertOneAsync(document, cancellationToken: cancellationToken);
            return AppendOutcome.Accepted;
        }
        catch (MongoWriteException exception) when (exception.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            return await IsMajorityCommittedAsync(occupancyEvent.EventId, cancellationToken)
                ? AppendOutcome.Duplicate
                : AppendOutcome.Unavailable;
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            LogAppendFailed(logger, occupancyEvent.EventId, exception);
            return AppendOutcome.Unavailable;
        }
    }

    /// <summary>Read concern majority: "the documents read are durable and guaranteed to not roll back".</summary>
    private async Task<bool> IsMajorityCommittedAsync(Guid eventId, CancellationToken cancellationToken)
    {
        try
        {
            return await collection.WithReadConcern(ReadConcern.Majority)
                .Find(new BsonDocument("_id", OccupancyEventDocument.Uuid(eventId)))
                .Limit(1)
                .AnyAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            LogAppendFailed(logger, eventId, exception);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was not confirmed by MongoDB; answering 503")]
    private static partial void LogAppendFailed(ILogger logger, Guid eventId, Exception exception);
}
