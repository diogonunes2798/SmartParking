using MongoDB.Bson;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Ingestion;

/// <summary>
/// An event as occupancy_events holds it (spec section 6.2), the same for the ingestion and the
/// bulk load: <c>_id</c> is the eventId, ids are standard UUIDs, and no <c>expireAt</c> on insert.
/// </summary>
internal static class OccupancyEventDocument
{
    public static BsonDocument From(OccupancyEvent occupancyEvent)
    {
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

        return document;
    }

    public static BsonBinaryData Uuid(Guid value) => new(value, GuidRepresentation.Standard);
}
