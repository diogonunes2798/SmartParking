using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Infrastructure.Mongo.Ingestion;

namespace Parking.Infrastructure.Mongo;

public static class MongoServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MongoDB client, the application database (<see cref="MongoSettings"/>; a
    /// configured instance registered earlier wins), the ingestion stores and the readiness check.
    /// </summary>
    public static IServiceCollection AddMongoInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton<IMongoClient>(_ => new MongoClient(connectionString));
        services.TryAddSingleton(new MongoSettings());
        services.AddSingleton(provider => provider.GetRequiredService<IMongoClient>()
            .GetDatabase(provider.GetRequiredService<MongoSettings>().Database));
        services.AddSingleton<IOccupancyEventStore, MongoOccupancyEventStore>();
        services.AddSingleton<IRejectedEventStore, MongoRejectedEventStore>();
        services.AddHealthChecks()
            .AddCheck<MongoHealthCheck>("mongo", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
