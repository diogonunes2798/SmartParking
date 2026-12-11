using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Availability;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoAvailabilityReadModel(IMongoDatabase database) : IAvailabilityReadModel
{
    private static readonly VehicleType[] AllTypes = Enum.GetValues<VehicleType>();

    public async Task<AvailabilitySnapshot?> GetAsync(AvailabilityQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var types = query.VehicleType is { } only ? [only] : AllTypes;
        // By ix_parks_zone or ix_parks_operator.
        IReadOnlyList<Guid> parkIds = query.Scope switch
        {
            AvailabilityScope.Park => [query.Id],
            AvailabilityScope.Zone => await ParkIdsAsync("zoneId", query.Id, cancellationToken),
            _ => await ParkIdsAsync("operatorId", query.Id, cancellationToken),
        };
        var free = await SlotCounts.FreeAsync(database, parkIds, cancellationToken);

        Dictionary<VehicleType, long> Of(Guid parkId) =>
            types.ToDictionary(type => type, type => free.GetValueOrDefault(parkId)?.GetValueOrDefault(type) ?? 0L);

        if (query.Scope != AvailabilityScope.Operator)
        {
            var counts = types.ToDictionary(type => type, type => parkIds.Sum(parkId => Of(parkId)[type]));
            return new AvailabilitySnapshot(query.Scope, query.Id, counts, counts.Values.Sum(), null);
        }

        // Every park of the operator, one with no free slot too.
        var parks = parkIds.Order()
            .Select(parkId => (Id: parkId, Free: Of(parkId)))
            .Select(park => new ParkAvailability(park.Id, park.Free, park.Free.Values.Sum()))
            .ToList();
        var total = types.ToDictionary(type => type, type => parks.Sum(park => park.Free[type]));
        return new AvailabilitySnapshot(query.Scope, query.Id, total, total.Values.Sum(), parks);
    }

    private async Task<List<Guid>> ParkIdsAsync(string element, Guid id, CancellationToken cancellationToken)
    {
        var parks = await database.GetCollection<BsonDocument>(MonolithicCollections.Parks)
            .Find(MongoFilters.By(element, id))
            .Project(new BsonDocument("_id", 1))
            .ToListAsync(cancellationToken);
        return [.. parks.Select(park => park["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard))];
    }
}
