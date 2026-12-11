using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Availability;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG: $geoNear over ix_parks_location, on a sphere, nearest first; then the free slots of what it found.</summary>
internal sealed class MongoNearbyParks(IMongoDatabase database, MonolithicSchema schema) : INearbyParks
{
    private static readonly VehicleType[] AllTypes = Enum.GetValues<VehicleType>();

    public async Task<IReadOnlyList<NearbyPark>?> FindAsync(
        double latitude, double longitude, double radiusMetres, CancellationToken cancellationToken)
    {
        // $geoNear fails without its index, which a first request may find still being built.
        await schema.EnsureAsync(cancellationToken);
        var pipeline = new[]
        {
            // $geoNear has to be the first stage; GeoJSON puts the longitude first.
            new BsonDocument("$geoNear", new BsonDocument
            {
                { "near", new BsonDocument { { "type", "Point" }, { "coordinates", new BsonArray { longitude, latitude } } } },
                { "key", "location" },
                { "distanceField", "distance" },
                { "maxDistance", radiusMetres },
                { "spherical", true },
            }),
            BsonDocument.Parse("""{ "$sort": { "distance": 1, "_id": 1 } }"""),
            BsonDocument.Parse("""{ "$project": { "name": 1, "distance": 1 } }"""),
        };
        var near = await (await database.GetCollection<BsonDocument>(MonolithicCollections.Parks)
                .AggregateAsync<BsonDocument>(pipeline, cancellationToken: cancellationToken))
            .ToListAsync(cancellationToken);
        var found = near
            .Select(park => (
                Id: park["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard),
                Name: park["name"].AsString,
                Distance: park["distance"].ToDouble()))
            .ToList();
        var free = await SlotCounts.FreeAsync(database, [.. found.Select(park => park.Id)], cancellationToken);

        return
        [
            .. found.Select(park =>
            {
                var counts = AllTypes.ToDictionary(type => type, type => free.GetValueOrDefault(park.Id)?.GetValueOrDefault(type) ?? 0L);
                return new NearbyPark(park.Id, park.Name, park.Distance, counts, counts.Values.Sum());
            }),
        ];
    }
}
