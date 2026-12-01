using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.Infrastructure.Mongo.Ingestion;

namespace Parking.Infrastructure.Mongo;

public static class MongoServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MongoDB client, the application database (<see cref="MongoSettings"/>; a
    /// configured instance registered earlier wins), the ingestion stores, the index initializer (run in the background at startup) and the readiness check.
    /// </summary>
    public static IServiceCollection AddMongoInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton<IMongoClient>(_ => new MongoClient(connectionString));
        services.TryAddSingleton(new MongoSettings());
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<MongoSettings>();
            return provider.GetRequiredService<IMongoClient>().GetDatabase(settings.Database, new MongoDatabaseSettings
            {
                // mongodb.md: w: majority, j: true from configuration; reads from the primary.
                WriteConcern = settings.WriteConcern.ToWriteConcern(),
                ReadPreference = ReadPreference.Primary,
            });
        });
        services.AddSingleton<MongoIndexInitializer>();
        services.AddHostedService<MongoIndexWorker>();
        services.AddSingleton<IOccupancyEventStore, MongoOccupancyEventStore>();
        services.AddSingleton<IRejectedEventStore, MongoRejectedEventStore>();
        services.AddSingleton<IPendingEvents, MongoPendingEvents>();
        services.AddSingleton<IStalePendingEvents, MongoStalePendingEvents>();
        services.AddHealthChecks()
            .AddCheck<MongoHealthCheck>("mongo", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
