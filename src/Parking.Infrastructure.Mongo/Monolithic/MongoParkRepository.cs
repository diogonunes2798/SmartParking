using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Parks;
using Parking.Domain.Parks;

namespace Parking.Infrastructure.Mongo.Monolithic;

internal sealed class MongoParkRepository(MongoCommandContext context) : IParkRepository
{
    public async Task<Park?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.ReadAsync<Park>(MonolithicCollections.Parks, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    public async Task<Park?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.TrackAsync<Park>(MonolithicCollections.Parks, MongoFilters.By("_id", id), cancellationToken)).SingleOrDefault();

    // The whole catalogue, with names ordered as a language collation does, not by code point.
    public async Task<IReadOnlyList<Park>> ListAsync(CancellationToken cancellationToken) =>
        await context.ReadAsync<Park>(
            MonolithicCollections.Parks, [], cancellationToken,
            new FindOptions { Collation = MonolithicTextOrder.Collation },
            Builders<BsonDocument>.Sort.Ascending("name").Ascending("_id"));

    public void Add(Park park)
    {
        ArgumentNullException.ThrowIfNull(park);
        context.Add(MonolithicCollections.Parks, park.Id, park);
    }
}
