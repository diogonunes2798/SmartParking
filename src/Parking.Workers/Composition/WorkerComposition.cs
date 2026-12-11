using Microsoft.Extensions.Diagnostics.HealthChecks;
using Parking.Application.Analytics;
using Parking.Application.Diagnostics;
using Parking.Application.DomainProjection;
using Parking.Application.Lifecycle;
using Parking.Application.Messaging;
using Parking.Application.Projection;
using Parking.Application.Rebuild;
using Parking.Application.Republishing;
using Parking.Application.Time;
using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.Postgres;
using Parking.Infrastructure.Redis;
using Parking.Telemetry;
using Parking.Workers.Analytics;
using Parking.Workers.DomainProjection;
using Parking.Workers.Health;
using Parking.Workers.Outbox;
using Parking.Workers.Projection;
using Parking.Workers.Rebuild;

namespace Parking.Workers.Composition;

/// <summary>
/// The Workers host's only variant switch (architecture.md). In H, the outbox publisher sends
/// messaging.outbox to stream:domain. V-PG and V-MG have no bus and no publisher (Q1). The
/// per-instance topology of Q9a is the Workers:Singletons setting (F3 step 12c).
/// </summary>
internal static class WorkerComposition
{
    private const string ReadinessTag = "ready";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddWorkers(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<TimeProvider>(OffsetTimeProvider.FromSetting(configuration[OffsetTimeProvider.SettingName]));
        services.AddParkingTelemetry(configuration, "parking-workers");

        switch (configuration["Persistence:Variant"])
        {
            case "H":
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
                // Registered before the infrastructure, whose TryAdd keeps the default only when none is configured.
                services.AddSingleton(configuration.GetSection(RedisStreamSettings.SectionName).Get<RedisStreamSettings>() ?? new RedisStreamSettings());
                services.AddRedisInfrastructure(Required(configuration, "Redis"), ReadinessTag, CheckTimeout, configuration["Redis:TlsCaFile"]);
                // Q9a: instance 1 also runs the services that must have one instance; the others only project.
                var singletons = configuration.GetValue("Workers:Singletons", true);
                services.AddOutboxPublishing(configuration, singletons);
                services.AddOccupancyProjection(configuration);
                services.AddOccupancyRepublishing(configuration, singletons);
                services.AddDomainProjection(configuration, singletons);
                services.AddAggregation(configuration, singletons);
                services.AddMongoArchive();
                // Only a variant with an inbox has one to prune.
                services.AddSingleton<InboxRetention>();
                services.AddAvailabilityRebuild(configuration, singletons);
                break;
            case "VPG":
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                // Nothing to publish, project or rebuild (Q1): the aggregation, the lifecycle and the purge.
                services.AddPostgresMonolithicIngestion();
                services.AddAggregation(configuration, configuration.GetValue("Workers:Singletons", true));
                services.AddPostgresMonolithicArchive();
                if (configuration.GetValue("Workers:Singletons", true))
                {
                    services.AddPostgresRejectedEventPurge();
                }

                break;
            case "VMG":
                services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
                // As in V-PG, only the aggregation and the lifecycle; rejected events expire by their TTL index.
                services.AddMongoMonolithicIngestion();
                services.AddMongoMonolithicCommands();
                services.AddMongoMonolithicAnalytics();
                services.AddAggregation(configuration, configuration.GetValue("Workers:Singletons", true));
                services.AddMongoArchive();
                break;
            case var other:
                throw new InvalidOperationException($"Persistence:Variant must be one of H, VPG, VMG; got '{other}'.");
        }

        // A Workers container has no port: its healthcheck reads this file (F3 step 12c).
        if (configuration["Workers:HealthFile"] is { Length: > 0 } healthFile)
        {
            services.AddSingleton<IHealthCheckPublisher>(new HeartbeatHealthPublisher(healthFile));
            services.Configure<HealthCheckPublisherOptions>(options =>
            {
                options.Delay = TimeSpan.FromSeconds(2);
                options.Period = TimeSpan.FromSeconds(10);
                options.Predicate = registration => registration.Tags.Contains(ReadinessTag);
            });
        }

        return services;
    }

    private static IServiceCollection AddOutboxPublishing(this IServiceCollection services, IConfiguration configuration, bool runWorker)
    {
        var settings = configuration.GetSection(OutboxPublisherSettings.SectionName).Get<OutboxPublisherSettings>() ?? new OutboxPublisherSettings();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.BatchSize, "Outbox:BatchSize");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.PollInterval, TimeSpan.Zero, "Outbox:PollInterval");

        services.AddSingleton(settings);
        services.AddScoped<OutboxPublisher>();
        if (runWorker)
        {
            services.AddHostedService<OutboxPublisherWorker>();
        }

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

    private static IServiceCollection AddOccupancyRepublishing(this IServiceCollection services, IConfiguration configuration, bool runWorker)
    {
        var settings = configuration.GetSection(RepublisherSettings.SectionName).Get<RepublisherSettings>() ?? new RepublisherSettings();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.Interval, TimeSpan.Zero, "Republisher:Interval");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.Age, TimeSpan.Zero, "Republisher:Age");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.BatchSize, "Republisher:BatchSize");
        ArgumentOutOfRangeException.ThrowIfNegative(settings.MaxBacklog, "Republisher:MaxBacklog");

        services.AddSingleton(settings);
        services.AddSingleton<OccupancyRepublisher>();
        if (runWorker)
        {
            services.AddHostedService<OccupancyRepublisherWorker>();
        }

        return services;
    }

    private static IServiceCollection AddDomainProjection(this IServiceCollection services, IConfiguration configuration, bool runReconciler)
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
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<ConfigurationProjector>(
            provider, provider.GetRequiredKeyedService<IDomainStreamConsumer>(ConfigurationProjector.ConsumerName)));
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<RevenueProjector>(
            provider, provider.GetRequiredKeyedService<IDomainStreamConsumer>(RevenueProjector.ConsumerName)));
        services.AddSingleton<OutboxReconciler>();
        services.AddHostedService<ConfigurationProjectorWorker>();
        services.AddHostedService<RevenueProjectorWorker>();
        if (runReconciler)
        {
            services.AddHostedService<OutboxReconcilerWorker>();
        }

        return services;
    }

    private static IServiceCollection AddAggregation(this IServiceCollection services, IConfiguration configuration, bool runWorker)
    {
        var settings = configuration.GetSection(AggregationSettings.SectionName).Get<AggregationSettings>() ?? new AggregationSettings();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.Interval, TimeSpan.Zero, "Aggregation:Interval");
        ArgumentOutOfRangeException.ThrowIfLessThan(settings.SettleDelay, TimeSpan.Zero, "Aggregation:SettleDelay");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.Overlap, TimeSpan.Zero, "Aggregation:Overlap");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(settings.ChunkHours, "Aggregation:ChunkHours");

        var lifecycle = configuration.GetSection(LifecycleSettings.SectionName).Get<LifecycleSettings>() ?? new LifecycleSettings();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lifecycle.RetentionDays, "Lifecycle:RetentionDays");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lifecycle.Interval, TimeSpan.Zero, "Lifecycle:Interval");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lifecycle.BatchSize, "Lifecycle:BatchSize");
        if (lifecycle.Enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(lifecycle.ArchiveDirectory, "Lifecycle:ArchiveDirectory");
        }

        services.AddSingleton(settings);
        services.AddSingleton(lifecycle);
        services.AddSingleton<AnalyticsMetrics>();
        services.AddSingleton<OccupancyAggregator>();
        ArgumentOutOfRangeException.ThrowIfLessThan(lifecycle.InboxMargin, TimeSpan.Zero, "Lifecycle:InboxMargin");
        services.AddSingleton<LifecycleRunner>();
        if (runWorker)
        {
            services.AddHostedService<AnalyticsWorker>();
        }

        return services;
    }

    private static IServiceCollection AddAvailabilityRebuild(this IServiceCollection services, IConfiguration configuration, bool runWorker)
    {
        var settings = configuration.GetSection(RebuildSettings.SectionName).Get<RebuildSettings>() ?? new RebuildSettings();
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(settings.PollInterval, TimeSpan.Zero, "Rebuild:PollInterval");

        services.AddSingleton(settings);
        services.AddSingleton(configuration.GetSection(RedisAvailabilitySettings.SectionName).Get<RedisAvailabilitySettings>() ?? new RedisAvailabilitySettings());
        services.AddAvailabilityRebuildInfrastructure();
        services.AddSingleton<AvailabilityRebuilder>();
        if (runWorker && settings.Enabled)
        {
            services.AddHostedService<AvailabilityRebuildWorker>();
        }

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
