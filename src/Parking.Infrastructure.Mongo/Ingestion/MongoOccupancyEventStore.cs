using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// Inserts an accepted event into occupancy_events (spec section 6.2): <c>_id</c> is the eventId,
/// ids are standard UUIDs, <c>pending: true</c> until the projector applies it, and no
/// <c>expireAt</c> on insert (mongodb.md: set only by the archive, never on insert).
/// </summary>
internal sealed class MongoOccupancyEventStore(IMongoDatabase database) : IOccupancyEventStore
{
    private readonly IMongoCollection<BsonDocument> collection = database
        .GetCollection<BsonDocument>(MongoCollections.OccupancyEvents)
        .WithWriteConcern(MongoWriteConcerns.MajorityJournaled);

    public async Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        var document = new BsonDocument
        {
            { "_id", Uuid(occupancyEvent.EventId) },
            { "sensorId", Uuid(occupancyEvent.SensorId) },
            { "slotId", Uuid(occupancyEvent.SlotId) },
            { "parkId", Uuid(occupancyEvent.ParkId) },
            { "zoneId", Uuid(occupancyEvent.ZoneId) },
            { "type", occupancyEvent.Type },
            { "occurredAt", occupancyEvent.OccurredAt.UtcDateTime },
            { "receivedAt", occupancyEvent.ReceivedAt.UtcDateTime },
        };
        if (occupancyEvent.SensorType is { } sensorType)
        {
            document.Add("sensorType", sensorType);
        }

        if (occupancyEvent.MetadataJson is { } metadata)
        {
            document.Add("metadata", BsonDocument.Parse(metadata));
        }

        document.Add("pending", true);

        await collection.InsertOneAsync(document, cancellationToken: cancellationToken);
        return AppendOutcome.Accepted;
    }

    private static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
