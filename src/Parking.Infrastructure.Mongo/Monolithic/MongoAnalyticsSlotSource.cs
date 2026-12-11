using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG: every slot with its park's zone, once per aggregation run; the whole catalogue, so no index.</summary>
internal sealed class MongoAnalyticsSlotSource(IMongoDatabase database) : IAnalyticsSlotSource
{
    public async Task<IReadOnlyList<AnalyticsSlot>> ListAsync(CancellationToken cancellationToken)
    {
        var pipeline = new[]
        {
            BsonDocument.Parse("""{ "$lookup": { "from": "parks", "localField": "parkId", "foreignField": "_id", "as": "park" } }"""),
            new BsonDocument("$unwind", "$park"),
        };
        var slots = await (await database.GetCollection<BsonDocument>(MonolithicCollections.Slots)
                .AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);
        return
        [
            .. slots.Select(slot => new AnalyticsSlot(
                Id(slot["_id"]),
                Id(slot["parkId"]),
                Id(slot["park"].AsBsonDocument["zoneId"]),
                Enum.Parse<VehicleType>(slot["vehicleType"].AsString),
                slot["isActive"].AsBoolean)),
        ];
    }

    private static Guid Id(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
