using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Tariffs;
using Parking.Domain.Tariffs;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoTariffRepository(MongoCommandContext context) : ITariffRepository
{
    public async Task<Tariff?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<Tariff>(MonolithicCollections.Tariffs, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public async Task<Tariff?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.TrackAsync<Tariff>(MonolithicCollections.Tariffs, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    // Uses ix_tariffs_zone_from. The same half-open period as Tariff.IsValidAt; periods never overlap.
    public async Task<Tariff?> FindValidAtAsync(Guid zoneId, DateTimeOffset instant, CancellationToken cancellationToken)
    {
        var filter = MongoFilters.By("zoneId", zoneId);
        filter.Add("validFrom", new BsonDocument("$lte", instant.UtcDateTime));
        filter.Add("$or", new BsonArray
        {
            new BsonDocument("validTo", BsonNull.Value),
            new BsonDocument("validTo", new BsonDocument("$gt", instant.UtcDateTime)),
        });
        return (await context.ReadAsync<Tariff>(MonolithicCollections.Tariffs, filter, cancellationToken)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<Tariff>> ListByZoneAsync(Guid zoneId, CancellationToken cancellationToken) =>
        await context.ReadAsync<Tariff>(
            MonolithicCollections.Tariffs, MongoFilters.By("zoneId", zoneId), cancellationToken,
            sort: Builders<BsonDocument>.Sort.Ascending("validFrom"));

    public void Add(Tariff tariff)
    {
        ArgumentNullException.ThrowIfNull(tariff);
        context.Add(MonolithicCollections.Tariffs, tariff.Id, tariff);
    }
}
