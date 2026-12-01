using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Parking.Infrastructure.Postgres;

public static class PostgresServiceCollectionExtensions
{
    /// <summary>
    /// Registers the PostgreSQL data source and its readiness check.
    /// </summary>
    public static IServiceCollection AddPostgresInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
