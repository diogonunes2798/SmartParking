using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Slots;
using Parking.Domain.Slots;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoSlotRepository(MongoCommandContext context) : ISlotRepository
{
    public async Task<ParkingSlot?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<ParkingSlot>(MonolithicCollections.Slots, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public async Task<ParkingSlot?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.TrackAsync<ParkingSlot>(MonolithicCollections.Slots, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    // Uses uq_slots_park_code for the park; the collation's order is applied to its slots afterwards.
    public async Task<IReadOnlyList<ParkingSlot>> ListByParkAsync(Guid parkId, CancellationToken cancellationToken) =>
        await context.ReadAsync<ParkingSlot>(
            MonolithicCollections.Slots, MongoFilters.By("parkId", parkId), cancellationToken,
            new FindOptions { Collation = MonolithicTextOrder.Collation },
            sort: Builders<BsonDocument>.Sort.Ascending("code"));

    public void Add(ParkingSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        context.Add(MonolithicCollections.Slots, slot.Id, slot);
    }
}
