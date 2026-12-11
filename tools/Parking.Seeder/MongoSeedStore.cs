using Parking.Infrastructure.Mongo;

namespace Parking.Seeder;

/// <summary>
/// H and V-MG: the event indexes exist before the first event, so that loaded events are indexed as they are
/// inserted, like ingested ones.
/// </summary>
internal sealed class MongoSeedStore(IServiceProvider services) : ISeedStore
{
    public Task PrepareAsync(CancellationToken cancellationToken) => services.InitializeMongoIndexesAsync(cancellationToken);
}
