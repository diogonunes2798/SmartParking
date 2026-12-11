using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parking.Application.Availability;
using Parking.Application.DomainProjection;
using Parking.Application.Ingestion;
using Parking.Application.Messaging;
using Parking.Application.Projection;
using Parking.Application.Rebuild;
using Parking.Application.Republishing;
using Parking.Infrastructure.Redis.DomainProjection;
using Parking.Infrastructure.Redis.Ingestion;
using Parking.Infrastructure.Redis.Messaging;
using Parking.Infrastructure.Redis.Occupancy;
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
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout, string? tlsCaFile = null,
        bool separateReads = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var options = RedisOptionsFactory.Create(connectionString, tlsCaFile);

        // A factory registration, so the container disposes the connection at shutdown.
        services.AddSingleton(provider => new RedisConnection(options, Profiling(provider)));
        // Its own options, so the two connections share no certificate handler.
        services.AddKeyedSingleton(RedisConnectionKeys.Reads, (provider, _) => separateReads
            ? new RedisConnection(RedisOptionsFactory.Create(connectionString, tlsCaFile), Profiling(provider))
            : provider.GetRequiredService<RedisConnection>());
        services.AddHostedService<RedisWarmUp>();
        services.TryAddSingleton(new RedisStreamSettings());
        services.TryAddSingleton<IEventBus, RedisEventBus>();
        services.TryAddSingleton<IOccupancyStreamPublisher, RedisOccupancyStreamPublisher>();
        services.TryAddSingleton(new RedisAvailabilitySettings());
        services.TryAddSingleton<IAvailabilityReadModel, RedisAvailabilityReadModel>();
        services.TryAddSingleton<INearbyParks, RedisNearbyParks>();
        services.AddHealthChecks()
            .AddCheck<RedisHealthCheck>("redis", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }

    /// <summary>
    /// Diagnosis only (F5-E3-PROFILE): records the stages of every command of the connections that
    /// <see cref="AddRedisInfrastructure"/> registers. Without this call they have no profiler.
    /// </summary>
    public static IServiceCollection AddRedisCommandProfiling(this IServiceCollection services)
    {
        services.AddSingleton<RedisCommandProfiler>();
        services.AddHostedService(provider => provider.GetRequiredService<RedisCommandProfiler>());
        return services;
    }

    /// <summary>
    /// Variant H: wraps the <see cref="IOccupancyEventStore"/> registered so far (MongoDB) so that
    /// accepted events are then added to stream:occupancy (spec section 7.1, step 3). Call it after
    /// the store and the Redis infrastructure are registered.
    /// </summary>
    public static IServiceCollection AddOccupancyStreamPublishing(this IServiceCollection services)
    {
        var stored = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(IOccupancyEventStore))
            ?? throw new InvalidOperationException("Register the occupancy event store before its stream publishing.");
        services.Remove(stored);
        services.Add(ServiceDescriptor.Describe(
            typeof(IOccupancyEventStore),
            provider => new StreamPublishingOccupancyEventStore((IOccupancyEventStore)Create(provider, stored), provider.GetRequiredService<IOccupancyStreamPublisher>()),
            stored.Lifetime));
        return services;
    }

    /// <summary>
    /// Variant H, Workers host: the occupancy stream consumer and the Lua projection used by the
    /// projector (spec section 7.1, steps 5 to 7). Needs <see cref="Parking.Application.Projection.ProjectionSettings"/>.
    /// </summary>
    public static IServiceCollection AddOccupancyProjectionInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IOccupancyStreamConsumer, RedisOccupancyStreamConsumer>();
        services.AddSingleton<IOccupancyStateProjection, RedisOccupancyStateProjection>();
        services.AddSingleton<IProjectionBacklog, RedisProjectionBacklog>();
        return services;
    }

    /// <summary>
    /// Variant H, Workers host: the stream:domain consumers of the configuration and revenue
    /// projectors (keyed by their group name), the Lua configuration projection and the group backlog the reconciler checks (spec section 7.2, steps 3 and 4).
    /// Needs <see cref="Parking.Application.DomainProjection.DomainProjectionSettings"/>.
    /// </summary>
    public static IServiceCollection AddDomainProjectionInfrastructure(this IServiceCollection services)
    {
        foreach (var group in new[] { ConfigurationProjector.ConsumerName, RevenueProjector.ConsumerName })
        {
            services.AddKeyedSingleton<IDomainStreamConsumer>(group, (provider, _) =>
                ActivatorUtilities.CreateInstance<RedisDomainStreamConsumer>(provider, group));
        }

        services.AddSingleton<IConfigurationProjection, RedisConfigurationProjection>();
        services.AddSingleton<IDomainBacklog, RedisDomainBacklog>();
        services.AddSingleton<IDomainStreamHistory, RedisDomainStreamHistory>();
        return services;
    }

    /// <summary>
    /// Variant H, Workers host: the writes of the availability rebuild (spec section 7.3). Needs the
    /// projection settings, whose group it creates.
    /// </summary>
    public static IServiceCollection AddAvailabilityRebuildInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IAvailabilityRebuildStore, RedisAvailabilityRebuildStore>();
        return services;
    }

    // There only when AddRedisCommandProfiling was called.
    private static Action<IConnectionMultiplexer>? Profiling(IServiceProvider provider) =>
        provider.GetService<RedisCommandProfiler>() is { } profiler ? profiler.Attach : null;

    private static object Create(IServiceProvider provider, ServiceDescriptor descriptor) =>
        descriptor.ImplementationInstance
        ?? descriptor.ImplementationFactory?.Invoke(provider)
        ?? ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!);
}
