extern alias workers;

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>
/// The simulated clock of report section 7.1.3 (F5-7A): <c>Clock:Offset</c> shifts the application's
/// time in both hosts. Token lifetimes and the TTL of rejected_events stay on the real clock.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SimulatedClockTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private const string Offset = "-100.00:00:00";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Api_WithAClockOffset_AcceptsAndRejectsEventsBySimulatedTime()
    {
        var database = $"clock_{Guid.CreateVersion7():N}";
        await using var factory = new ApiFactory(postgres, mongo, redis) { KeepHostClock = true };
        await using var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Clock:Offset", Offset)
            .UseSetting("Mongo:Database", database)
            .UseSetting("Redis:Streams:OccupancyStreamKey", $"stream:occupancy:{database}"));
        var clock = api.Services.GetRequiredService<TimeProvider>();
        // The catalogue and the token are made with the host's own factory settings.
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, Ct);
        using var sensor = api.CreateClient();
        sensor.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create(["Sensor"]));

        async Task<HttpStatusCode> PostAsync(DateTimeOffset occurredAt)
        {
            var body = IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, occurredAt: IngestionApi.Utc(occurredAt));
            using var response = await IngestionApi.PostRawAsync(sensor, body, Ct);
            return response.StatusCode;
        }

        var now = await PostAsync(clock.GetUtcNow());
        var tooFar = await PostAsync(clock.GetUtcNow().AddMinutes(6));
        var realNow = await PostAsync(DateTimeOffset.UtcNow);

        Assert.InRange(DateTimeOffset.UtcNow - clock.GetUtcNow(), TimeSpan.FromDays(100) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(100) + TimeSpan.FromMinutes(1));
        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (now, tooFar, realNow));
        var mongoDatabase = mongo.Client.GetDatabase(database);
        var stored = Assert.Single(await mongoDatabase.GetCollection<BsonDocument>("occupancy_events").Find(new BsonDocument()).ToListAsync(Ct));
        Assert.InRange(stored["receivedAt"].ToUniversalTime(), clock.GetUtcNow().UtcDateTime.AddMinutes(-1), clock.GetUtcNow().UtcDateTime);
        var rejected = await mongoDatabase.GetCollection<BsonDocument>("rejected_events").Find(new BsonDocument()).ToListAsync(Ct);
        // The TTL monitor ignores the simulated clock (F3-D8): 30 days ahead of the real one.
        Assert.All(rejected, r => Assert.InRange(
            r["expireAt"].ToUniversalTime(), DateTime.UtcNow.AddDays(30).AddMinutes(-1), DateTime.UtcNow.AddDays(30).AddMinutes(1)));
    }

    [Fact]
    public async Task Workers_WithAClockOffset_RunOnSimulatedTime()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Clock:Offset"] = Offset,
        }).Build();
        await using var services = new ServiceCollection().AddLogging().AddWorkers(configuration).BuildServiceProvider();

        var difference = DateTimeOffset.UtcNow - services.GetRequiredService<TimeProvider>().GetUtcNow();

        Assert.InRange(difference, TimeSpan.FromDays(100) - TimeSpan.FromMinutes(1), TimeSpan.FromDays(100) + TimeSpan.FromMinutes(1));
    }
}
