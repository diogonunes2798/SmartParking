using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo;

public static class MongoServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MongoDB client and its readiness check.
    /// </summary>
    public static IServiceCollection AddMongoInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton<IMongoClient>(_ => new MongoClient(connectionString));
        services.AddHealthChecks()
            .AddCheck<MongoHealthCheck>("mongo", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
