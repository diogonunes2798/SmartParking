using Parking.Application.Diagnostics;
using Parking.Application.DomainProjection;
using Parking.Application.Messaging;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.Postgres;
using Parking.Infrastructure.Redis;
using Parking.Telemetry;
using Parking.Workers.DomainProjection;
using Parking.Workers.Outbox;
using Parking.Workers.Projection;

namespace Parking.Workers.Composition;

/// <summary>
/// The Workers host's only variant switch (architecture.md). In H, the outbox publisher sends
/// messaging.outbox to stream:domain. V-PG and V-MG have no bus and no publisher (Q1). The
/// per-instance topology of Q9a (publisher on instance 1 only) is configured in F3.
/// </summary>
internal static class WorkerComposition
{
    private const string ReadinessTag = "ready";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddWorkers(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddParkingTelemetry(configuration, "parking-workers");

        switch (configuration["Persistence:Variant"])
        {
            case "H":
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout);
                // Registered before the infrastructure, whose TryAdd keeps the default only when none is configured.
                services.AddSingleton(configuration.GetSection(RedisStreamSettings.SectionName).Get<RedisStreamSettings>() ?? new RedisStreamSettings());
                services.AddRedisInfrastructure(Required(configuration, "Redis"), ReadinessTag, CheckTimeout);
                services.AddOutboxPublishing(configuration);
                services.AddOccupancyProjection(configuration);
                services.AddOccupancyRepublishing(configuration);
                services.AddDomainProjection(configuration);
                break;
            case "VPG":
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                break;
            case "VMG":
                services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout);
                break;
            case var other:
                throw new InvalidOperationException($"Persistence:Variant must be one of H, VPG, VMG; got '{other}'.");
        }

        return services;
    }

    private static IServiceCollection AddOutboxPublishing(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(OutboxPublisherSettings.SectionName).Get<OutboxPublisherSettings>() ?? new OutboxPublisherSettings();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.BatchSize, "Outbox:BatchSize");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.PollInterval, TimeSpan.Zero, "Outbox:PollInterval");

        services.AddSingleton(settings);
        services.AddScoped<OutboxPublisher>();
        services.AddHostedService<OutboxPublisherWorker>();
        return services;
    }

    private static IServiceCollection AddOccupancyProjection(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(ProjectionSettings.SectionName).Get<ProjectionSettings>() ?? new ProjectionSettings();
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.GroupName, "Projection:GroupName");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.BatchSize, "Projection:BatchSize");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.PollInterval, TimeSpan.Zero, "Projection:PollInterval");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.ClaimMinIdle, TimeSpan.Zero, "Projection:ClaimMinIdle");
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.ClaimInterval, TimeSpan.Zero, "Projection:ClaimInterval");

        services.AddSingleton(settings);
        services.AddOccupancyProjectionInfrastructure();
        services.AddSingleton<ConsistencyMetrics>();
        services.AddSingleton<OccupancyProjector>();
        services.AddHostedService<OccupancyProjectorWorker>();
        return services;
    }

    private static IServiceCollection AddOccupancyRepublishing(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = configuration.GetSection(RepublisherSettings.SectionName).Get<RepublisherSettings>() ?? new RepublisherSettings();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.Interval, TimeSpan.Zero, "Republisher:Interval");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.Age, TimeSpan.Zero, "Republisher:Age");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.BatchSize, "Republisher:BatchSize");
        ArgumentOutOfRangeException.ThrowIfNegative(settings.MaxBacklog, "Republisher:MaxBacklog");

        services.AddSingleton(settings);
        services.AddSingleton<OccupancyRepublisher>();
        services.AddHostedService<OccupancyRepublisherWorker>();
        return services;
    }

    private static IServiceCollection AddDomainProjection(this IServiceCollection services, IConfiguration configuration)
    {
        var projection = configuration.GetSection(DomainProjectionSettings.SectionName).Get<DomainProjectionSettings>() ?? new DomainProjectionSettings();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(projection.BatchSize, "DomainProjection:BatchSize");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(projection.PollInterval, TimeSpan.Zero, "DomainProjection:PollInterval");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(projection.ClaimMinIdle, TimeSpan.Zero, "DomainProjection:ClaimMinIdle");
        ArgumentOutOfRangeException.ThrowIfLessThan(projection.ClaimInterval, TimeSpan.Zero, "DomainProjection:ClaimInterval");
        var reconciler = configuration.GetSection(OutboxReconcilerSettings.SectionName).Get<OutboxReconcilerSettings>() ?? new OutboxReconcilerSettings();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(reconciler.Interval, TimeSpan.Zero, "OutboxReconciler:Interval");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(reconciler.Age, TimeSpan.Zero, "OutboxReconciler:Age");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reconciler.BatchSize, "OutboxReconciler:BatchSize");
        ArgumentOutOfRangeException.ThrowIfNegative(reconciler.MaxBacklog, "OutboxReconciler:MaxBacklog");

        services.AddSingleton(projection);
        services.AddSingleton(reconciler);
        services.AddDomainProjectionInfrastructure();
        services.AddSingleton<ConfigurationProjector>();
        services.AddSingleton<OutboxReconciler>();
        services.AddHostedService<ConfigurationProjectorWorker>();
        services.AddHostedService<OutboxReconcilerWorker>();
        return services;
    }

    private static string Required(IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"ConnectionStrings:{name} is required by the configured persistence variant.")
            : value;
    }
}
