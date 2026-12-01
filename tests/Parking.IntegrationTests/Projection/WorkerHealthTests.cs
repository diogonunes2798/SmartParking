extern alias workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// The Workers containers have no port, so their compose healthcheck reads a heartbeat file that the
/// host writes only while its readiness checks pass (F3 step 12c; orchestration.md: every container
/// has a healthcheck). A stale file means the host is not healthy.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WorkerHealthTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Publish_HealthyReport_WritesTheHeartbeatFile()
    {
        var path = HeartbeatPath();
        await using var services = WorkerServices(path);

        await Publisher(services).PublishAsync(Report(HealthStatus.Healthy), Ct);

        Assert.True(File.Exists(path));
        Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Publish_UnhealthyReport_LeavesTheHeartbeatFileAlone()
    {
        var path = HeartbeatPath();
        await using var services = WorkerServices(path);
        var publisher = Publisher(services);
        await publisher.PublishAsync(Report(HealthStatus.Healthy), Ct);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-5));

        await publisher.PublishAsync(Report(HealthStatus.Unhealthy), Ct);

        Assert.True(DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromMinutes(4));
    }

    [Fact]
    public async Task AddWorkers_WithoutHeartbeatFile_RegistersNoPublisher()
    {
        await using var services = WorkerServices(null);

        Assert.Empty(services.GetServices<IHealthCheckPublisher>());
    }

    private static IHealthCheckPublisher Publisher(ServiceProvider services) => services.GetServices<IHealthCheckPublisher>().Single();

    private static HealthReport Report(HealthStatus status) =>
        new(new Dictionary<string, HealthReportEntry> { ["probe"] = new(status, null, TimeSpan.Zero, null, null) }, TimeSpan.Zero);

    private static string HeartbeatPath() => Path.Combine(Path.GetTempPath(), $"parking-health-{Guid.CreateVersion7():N}");

    private ServiceProvider WorkerServices(string? heartbeat)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Workers:HealthFile"] = heartbeat,
        }).Build();

        return new ServiceCollection().AddLogging().AddWorkers(configuration).BuildServiceProvider();
    }
}
