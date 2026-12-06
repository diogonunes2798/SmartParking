using Microsoft.Extensions.DependencyInjection;

namespace Parking.Infrastructure.Mongo;

public static class MongoIndexExtensions
{
    /// <summary>
    /// Creates the indexes now, for a tool that writes without a running host: loaded events are then
    /// indexed as they are inserted, like ingested ones.
    /// </summary>
    public static Task InitializeMongoIndexesAsync(this IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(cancellationToken);
}
