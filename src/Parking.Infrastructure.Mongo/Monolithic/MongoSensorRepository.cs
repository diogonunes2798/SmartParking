using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Sensors;
using Parking.Domain.Sensors;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoSensorRepository(MongoCommandContext context) : ISensorRepository
{
    public async Task<Sensor?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<Sensor>(MonolithicCollections.Sensors, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public async Task<Sensor?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.TrackAsync<Sensor>(MonolithicCollections.Sensors, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    // Uses ix_sensors_slot (slotId, _id); version 7 ids order by creation.
    public async Task<IReadOnlyList<Sensor>> ListBySlotAsync(Guid slotId, CancellationToken cancellationToken) =>
        await context.ReadAsync<Sensor>(
            MonolithicCollections.Sensors, MongoFilters.By("slotId", slotId), cancellationToken,
            sort: Builders<BsonDocument>.Sort.Ascending("_id"));

    public void Add(Sensor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);
        context.Add(MonolithicCollections.Sensors, sensor.Id, sensor);
    }
}
