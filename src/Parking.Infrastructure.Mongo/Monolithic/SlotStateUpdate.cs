using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// The ordering rule of the Lua script as an update of <c>slot_state</c>: it advances only with a newer
/// <c>occurredAt</c> (tie: the greater <c>eventId</c>, whose binary order is its text order). The condition is
/// inside the update, not in its filter: in a transaction a failed upsert would abort the event with it.
/// </summary>
internal static class SlotStateUpdate
{
    public static UpdateDefinition<BsonDocument> For(OccupancyEvent occupancyEvent, DateTime occurredAt)
    {
        var eventId = MongoFilters.Uuid(occupancyEvent.EventId);
        var newer = new BsonDocument("$or", new BsonArray
        {
            new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", "$occurredAt"), "missing" }),
            new BsonDocument("$lt", new BsonArray { "$occurredAt", occurredAt }),
            new BsonDocument("$and", new BsonArray
            {
                new BsonDocument("$eq", new BsonArray { "$occurredAt", occurredAt }),
                new BsonDocument("$lt", new BsonArray { "$eventId", eventId }),
            }),
        });

        BsonDocument If(BsonValue value, string current) => new("$cond", new BsonArray { newer, value, current });

        return new BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>(
        [
            new BsonDocument("$set", new BsonDocument
            {
                // $literal: a type is data, never a field path.
                { "state", If(new BsonDocument("$literal", occupancyEvent.Type), "$state") },
                { "occurredAt", If(occurredAt, "$occurredAt") },
                { "eventId", If(eventId, "$eventId") },
            }),
        ]);
    }
}
