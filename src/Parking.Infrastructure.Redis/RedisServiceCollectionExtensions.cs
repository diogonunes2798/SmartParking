using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

public static class RedisServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Redis connection and its readiness check. The connection does
    /// not abort when Redis is down at startup, so readiness reports 503 instead of
    /// the process failing.
    /// </summary>
    public static IServiceCollection AddRedisInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;

        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
        services.AddHealthChecks()
            .AddCheck<RedisHealthCheck>("redis", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
