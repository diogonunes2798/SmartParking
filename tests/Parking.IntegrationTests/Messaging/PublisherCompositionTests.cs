extern alias workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.Application.Messaging;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Composition;
using workers::Parking.Workers.Outbox;

namespace Parking.IntegrationTests.Messaging;

/// <summary>
/// Only the Workers host publishes the outbox, and only in variant H (messaging.md, Q1): the API
/// writes to the outbox but never delivers, or it would publish what other requests just wrote.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PublisherCompositionTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, ApiFactory api)
    : IClassFixture<ApiFactory>
{
    [Fact]
    public void AddWorkers_VariantH_RegistersPublisherThatResolves()
    {
        using var services = WorkerServices("H");

        var hosted = services.GetServices<IHostedService>();

        Assert.Single(hosted.OfType<OutboxPublisherWorker>());
        using var scope = services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<OutboxPublisher>());
    }

    [Fact]
    public void AddWorkers_VariantVpg_HasNoPublisher()
    {
        using var services = WorkerServices("VPG");

        Assert.Empty(services.GetServices<IHostedService>().OfType<OutboxPublisherWorker>());
        Assert.Null(services.GetService<OutboxPublisherSettings>());
    }

    [Fact]
    public void ApiHost_VariantH_DoesNotPublish()
    {
        var services = api.Services;

        Assert.DoesNotContain(services.GetServices<IHostedService>(), service => service.GetType().Name.Contains("Outbox", StringComparison.Ordinal));
        Assert.Null(services.GetService<OutboxPublisherSettings>());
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
