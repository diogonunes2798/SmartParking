using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG: where each slot is and which sensor is active on it, joined from the live catalogue.</summary>
internal sealed class MongoTopologySource(IMongoDatabase database) : ITopologySource
{
    private readonly IMongoCollection<BsonDocument> slots = database.GetCollection<BsonDocument>(MonolithicCollections.Slots);

    public async Task<IReadOnlyList<SlotPlacement>> LoadAllAsync(CancellationToken cancellationToken) =>
        await ReadAsync([], cancellationToken);

    public async Task<PlacementLookup> FindAsync(Guid slotId, CancellationToken cancellationToken)
    {
        try
        {
            var placements = await ReadAsync(MongoFilters.By("_id", slotId), cancellationToken);
            return PlacementLookup.Found(placements.Count == 0 ? null : placements[0]);
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException)
        {
            return PlacementLookup.Unavailable;
        }
    }

    // One slot by _id; its park by _id; its active sensor by uq_sensors_active_slot.
    private async Task<List<SlotPlacement>> ReadAsync(BsonDocument filter, CancellationToken cancellationToken)
    {
        var pipeline = new[]
        {
            new BsonDocument("$match", filter),
            BsonDocument.Parse(
                """{ "$lookup": { "from": "parks", "localField": "parkId", "foreignField": "_id", "as": "park" } }"""),
            BsonDocument.Parse(
                """
                { "$lookup": { "from": "sensors", "localField": "_id", "foreignField": "slotId",
                               "pipeline": [ { "$match": { "status": "Active" } } ], "as": "sensor" } }
                """),
            new BsonDocument("$unwind", "$park"),
        };
        var found = await (await slots.AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken)).ToListAsync(cancellationToken);
        return
        [
            .. found.Select(slot => new SlotPlacement(
                Id(slot["_id"]),
                Id(slot["parkId"]),
                Id(slot["park"].AsBsonDocument["zoneId"]),
                slot["sensor"].AsBsonArray.FirstOrDefault() is BsonDocument sensor ? Id(sensor["_id"]) : null)),
        ];
    }

    private static Guid Id(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
