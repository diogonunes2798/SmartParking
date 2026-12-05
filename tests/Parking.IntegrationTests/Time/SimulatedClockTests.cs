extern alias workers;

using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Time;

/// <summary>
/// Both hosts follow Clock:Offset (decision F5-H), so a restored history continues from its own date.
/// Tokens and the expireAt read by MongoDB's TTL monitor stay on the real clock (mongodb.md); the
/// lifecycle's expireAt is covered by LifecycleTests.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SimulatedClockTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private const string Setting = "-100.00:00:00";
    private static readonly TimeSpan Offset = TimeSpan.FromDays(-100);
    private static readonly TimeSpan Slack = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Api_WithClockOffset_AcceptsAndStampsEventsInSimulatedTime()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new ApiFactory(postgres, mongo, redis) { ClockOffset = Setting };
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var simulated = DateTimeOffset.UtcNow + Offset;
        var body = IngestionApi.EventJson(eventId, sensorId, slotId, occurredAt: IngestionApi.Utc(simulated.AddSeconds(-1)));

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        Assert.NotNull(stored);
        Assert.InRange(stored["receivedAt"].ToUniversalTime(), (simulated - Slack).UtcDateTime, (simulated + Slack).UtcDateTime);
    }

    [Fact]
    public async Task Api_WithClockOffset_KeepsTheRejectionExpiryOnTheRealClock()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new ApiFactory(postgres, mongo, redis) { ClockOffset = Setting };
        using var client = IngestionApi.SensorClient(factory);
        var body = $$"""{"eventId":"{{Guid.CreateVersion7()}}","sensorId":""";

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var rejection = await IngestionApi.SingleRejectionAsync(mongo, body, ct);
        var real = DateTime.UtcNow.AddDays(30);
        Assert.InRange(rejection["expireAt"].ToUniversalTime(), real - Slack, real + Slack);
        var simulated = DateTime.UtcNow + Offset;
        Assert.InRange(rejection["receivedAt"].ToUniversalTime(), simulated - Slack, simulated + Slack);
    }

    [Fact]
    public void Workers_WithClockOffset_UseSimulatedTime()
    {
        using var services = WorkerServices(Setting);

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();

        var simulated = DateTimeOffset.UtcNow + Offset;
        Assert.InRange(now, simulated - Slack, simulated + Slack);
    }

    [Fact]
    public void Workers_WithUnreadableClockOffset_DoNotStart() =>
        Assert.Throws<InvalidOperationException>(() => WorkerServices("100"));

    private ServiceProvider WorkerServices(string offset)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Clock:Offset"] = offset,
        }).Build();

        return new ServiceCollection().AddLogging().AddWorkers(configuration).BuildServiceProvider();
    }
}
