using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// Writes rejected_events (spec section 6.2, A4). <c>expireAt</c> is 30 days ahead on the real
/// system clock, not the injected one: the TTL monitor ignores the simulated clock (F3-D8, the
/// same exception as the archive's <c>expireAt</c>). A store failure is logged and reported as
/// false, so the event is still rejected (F3-D2).
/// </summary>
internal sealed partial class MongoRejectedEventStore(IMongoDatabase database, ILogger<MongoRejectedEventStore> logger) : IRejectedEventStore
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private readonly IMongoCollection<BsonDocument> collection = database
        .GetCollection<BsonDocument>(MongoCollections.RejectedEvents)
        .WithWriteConcern(MongoWriteConcerns.MajorityJournaled);

    public async Task<bool> TryRecordAsync(RejectedEvent rejected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rejected);

        var errors = new BsonDocument();
        foreach (var (field, messages) in rejected.Errors)
        {
            errors.Add(field, new BsonArray(messages));
        }

        var document = new BsonDocument
        {
            { "_id", new BsonBinaryData(rejected.Id, GuidRepresentation.Standard) },
            { "receivedAt", rejected.ReceivedAt.UtcDateTime },
            { "code", rejected.Code },
            { "errors", errors },
            { "body", rejected.Body },
            { "bodyLength", rejected.BodyLength },
            { "truncated", rejected.Truncated },
            { "expireAt", TimeProvider.System.GetUtcNow().Add(Retention).UtcDateTime },
        };

        try
        {
            await collection.InsertOneAsync(document, cancellationToken: cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            LogRecordFailed(logger, rejected.Id, rejected.Code, exception);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected event {RejectionId} ({Code}) was not recorded")]
    private static partial void LogRecordFailed(ILogger logger, Guid rejectionId, string code, Exception exception);
}
