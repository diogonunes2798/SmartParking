using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parking.Application.Messaging;
using Parking.Infrastructure.Redis.Messaging;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

public static class RedisServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Redis connection (opened asynchronously, warmed up at startup), the event bus
    /// and the readiness check. The connection does not abort when Redis is down at startup, so
    /// readiness reports 503 instead of the process failing. Publishing is not started here:
    /// only the Workers host runs the outbox publisher.
    /// </summary>
    public static IServiceCollection AddRedisInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;

        // A factory registration, so the container disposes the connection at shutdown.
        services.AddSingleton(_ => new RedisConnection(options));
        services.AddHostedService<RedisWarmUp>();
        services.TryAddSingleton(new RedisStreamSettings());
        services.TryAddSingleton<IEventBus, RedisEventBus>();
        services.AddHealthChecks()
            .AddCheck<RedisHealthCheck>("redis", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
