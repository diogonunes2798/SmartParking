extern alias workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Composition;
using workers::Parking.Workers.Projection;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// The occupancy projector and republisher run in the Workers host and only in variant H: V-PG and V-MG project
/// in the event's transaction (Q1); the API never projects.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProjectorCompositionTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, ApiFactory api)
    : IClassFixture<ApiFactory>
{
    [Fact]
    public void AddWorkers_VariantH_RegistersProjectorAndRepublisherThatResolve()
    {
        using var services = WorkerServices("H");

        Assert.Single(services.GetServices<IHostedService>().OfType<OccupancyProjectorWorker>());
        Assert.NotNull(services.GetRequiredService<OccupancyProjector>());
        Assert.Single(services.GetServices<IHostedService>().OfType<OccupancyRepublisherWorker>());
        Assert.NotNull(services.GetRequiredService<OccupancyRepublisher>());
    }

    [Fact]
    public void AddWorkers_VariantVpg_HasNoProjectorOrRepublisher()
    {
        using var services = WorkerServices("VPG");

        Assert.Empty(services.GetServices<IHostedService>().OfType<OccupancyProjectorWorker>());
        Assert.Null(services.GetService<OccupancyProjector>());
        Assert.Empty(services.GetServices<IHostedService>().OfType<OccupancyRepublisherWorker>());
        Assert.Null(services.GetService<OccupancyRepublisher>());
    }

    [Fact]
    public void ApiHost_VariantH_DoesNotProject()
    {
        Assert.DoesNotContain(api.Services.GetServices<IHostedService>(), service => service.GetType().Name.Contains("Projector", StringComparison.Ordinal));
        Assert.Null(api.Services.GetService<OccupancyProjector>());
    }

    private ServiceProvider WorkerServices(string variant)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = variant,
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
        }).Build();

        return new ServiceCollection()
            .AddLogging()
            .AddWorkers(configuration)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }
}
