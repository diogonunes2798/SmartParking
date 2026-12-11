using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// The free slots of some parks by vehicle type, counted on each query from the live catalogue and the state
/// of each slot (decision 49a, as V-PG's 42a): active and not occupied. No counters and no cache.
/// </summary>
internal static class SlotCounts
{
    // The slots of the parks by uq_slots_park_code; each state by its _id.
    public static async Task<Dictionary<Guid, Dictionary<VehicleType, long>>> FreeAsync(
        IMongoDatabase database, IReadOnlyCollection<Guid> parkIds, CancellationToken cancellationToken)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument
            {
                { "parkId", new BsonDocument("$in", new BsonArray(parkIds.Select(MongoFilters.Uuid))) },
                { "isActive", true },
            }),
            BsonDocument.Parse("""{ "$lookup": { "from": "slot_state", "localField": "_id", "foreignField": "_id", "as": "state" } }"""),
            BsonDocument.Parse("""{ "$match": { "state.state": { "$ne": "occupied" } } }"""),
            BsonDocument.Parse("""{ "$group": { "_id": { "parkId": "$parkId", "vehicleType": "$vehicleType" }, "free": { "$sum": 1 } } }"""),
        };
        var groups = await (await database.GetCollection<BsonDocument>(MonolithicCollections.Slots)
                .AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);

        var free = new Dictionary<Guid, Dictionary<VehicleType, long>>();
        foreach (var group in groups)
        {
            var key = group["_id"].AsBsonDocument;
            var parkId = key["parkId"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
            if (!free.TryGetValue(parkId, out var counts))
            {
                free[parkId] = counts = [];
            }

            counts[Enum.Parse<VehicleType>(key["vehicleType"].AsString)] = group["free"].ToInt64();
        }

        return free;
    }
}
