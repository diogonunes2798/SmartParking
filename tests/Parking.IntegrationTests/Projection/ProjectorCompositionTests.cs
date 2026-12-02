extern alias workers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.Application.Analytics;
using Parking.Application.DomainProjection;
using Parking.Application.Messaging;
using Parking.Application.Projection;
using Parking.Application.Rebuild;
using Parking.Application.Republishing;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Analytics;
using workers::Parking.Workers.Composition;
using workers::Parking.Workers.DomainProjection;
using workers::Parking.Workers.Outbox;
using workers::Parking.Workers.Projection;
using workers::Parking.Workers.Rebuild;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// The occupancy and configuration projectors, the republisher and the outbox reconciler run in the Workers host and only in variant H: V-PG and V-MG project
/// in the event's transaction (Q1); the API never projects.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProjectorCompositionTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, ApiFactory api)
    : IClassFixture<ApiFactory>
{
    [Fact]
    public void AddWorkers_VariantH_RegistersTheProjectionServicesThatResolve()
    {
        using var services = WorkerServices("H");

        Assert.Single(services.GetServices<IHostedService>().OfType<OccupancyProjectorWorker>());
        Assert.NotNull(services.GetRequiredService<OccupancyProjector>());
        Assert.Single(services.GetServices<IHostedService>().OfType<OccupancyRepublisherWorker>());
        Assert.NotNull(services.GetRequiredService<OccupancyRepublisher>());
        Assert.Single(services.GetServices<IHostedService>().OfType<ConfigurationProjectorWorker>());
        Assert.NotNull(services.GetRequiredService<ConfigurationProjector>());
        Assert.Single(services.GetServices<IHostedService>().OfType<OutboxReconcilerWorker>());
        Assert.NotNull(services.GetRequiredService<OutboxReconciler>());
        Assert.Single(services.GetServices<IHostedService>().OfType<RevenueProjectorWorker>());
        Assert.NotNull(services.GetRequiredService<RevenueProjector>());
        Assert.Single(services.GetServices<IHostedService>().OfType<AnalyticsWorker>());
        Assert.NotNull(services.GetRequiredService<OccupancyAggregator>());
        Assert.Single(services.GetServices<IHostedService>().OfType<AvailabilityRebuildWorker>());
        Assert.NotNull(services.GetRequiredService<AvailabilityRebuilder>());
    }

    [Fact]
    public void AddWorkers_VariantVpg_HasNoProjectionServices()
    {
        using var services = WorkerServices("VPG");

        Assert.Empty(services.GetServices<IHostedService>().OfType<OccupancyProjectorWorker>());
        Assert.Null(services.GetService<OccupancyProjector>());
        Assert.Empty(services.GetServices<IHostedService>().OfType<OccupancyRepublisherWorker>());
        Assert.Null(services.GetService<OccupancyRepublisher>());
        Assert.Empty(services.GetServices<IHostedService>().OfType<ConfigurationProjectorWorker>());
        Assert.Null(services.GetService<ConfigurationProjector>());
        Assert.Empty(services.GetServices<IHostedService>().OfType<OutboxReconcilerWorker>());
        Assert.Null(services.GetService<OutboxReconciler>());
        Assert.Null(services.GetService<RevenueProjector>());
        // Aggregation of V-PG and V-MG is wired in F6.
        Assert.Null(services.GetService<OccupancyAggregator>());
    }

    [Fact]
    public void AddWorkers_SingletonsOff_KeepsOnlyTheProjectors()
    {
        using var services = WorkerServices("H", singletons: false);

        var hosted = services.GetServices<IHostedService>();
        Assert.Single(hosted.OfType<OccupancyProjectorWorker>());
        Assert.Single(hosted.OfType<ConfigurationProjectorWorker>());
        Assert.Single(hosted.OfType<RevenueProjectorWorker>());
        Assert.Empty(hosted.OfType<AnalyticsWorker>());
        Assert.Empty(hosted.OfType<AvailabilityRebuildWorker>());
        Assert.Empty(hosted.OfType<OutboxPublisherWorker>());
        Assert.Empty(hosted.OfType<OccupancyRepublisherWorker>());
        Assert.Empty(hosted.OfType<OutboxReconcilerWorker>());
    }

    [Fact]
    public void AddWorkers_DefaultSingletons_RunsThePublisherRepublisherAndReconciler()
    {
        using var services = WorkerServices("H");

        var hosted = services.GetServices<IHostedService>();
        Assert.Single(hosted.OfType<OutboxPublisherWorker>());
        Assert.Single(hosted.OfType<OccupancyRepublisherWorker>());
        Assert.Single(hosted.OfType<OutboxReconcilerWorker>());
    }

    [Fact]
    public void AddWorkers_RebuildDisabled_RunsNoRebuild()
    {
        using var services = WorkerServices("H", rebuild: false);

        Assert.Empty(services.GetServices<IHostedService>().OfType<AvailabilityRebuildWorker>());
    }

    [Fact]
    public void ApiHost_VariantH_DoesNotProject()
    {
        Assert.DoesNotContain(api.Services.GetServices<IHostedService>(), service => service.GetType().Name.Contains("Projector", StringComparison.Ordinal));
        Assert.Null(api.Services.GetService<OccupancyProjector>());
    }

    private ServiceProvider WorkerServices(string variant, bool? singletons = null, bool? rebuild = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = variant,
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Workers:Singletons"] = singletons?.ToString(),
        };
        // Only when set: a key with a null value would bind the switch to false.
        if (rebuild is { } enabled)
        {
            values["Rebuild:Enabled"] = enabled.ToString();
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        return new ServiceCollection()
            .AddLogging()
            .AddWorkers(configuration)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
