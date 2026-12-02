using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Parking.Infrastructure.Redis;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.DomainProjection;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Redis;

/// <summary>
/// The Redis users of the compose (deploy/redis/users.acl.template, F3 step 12d) against the real
/// flows: the API and a running Workers host connect as <c>parking_api</c> and <c>parking_workers</c>,
/// with the production key names, stream and group names, run ingestion, projection, republishing,
/// reconciliation and availability, and Redis denies nothing (<c>ACL LOG</c> stays empty). The
/// negative checks then show what each user cannot do.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class RedisAclTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture shared, DomainDatabase database, AclRedisFixture fixture)
    : IClassFixture<AclRedisFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Flows_AsTheApplicationUsers_AreNeverDenied()
    {
        var admin = fixture.Admin.GetDatabase();
        await fixture.Admin.GetServers().Single().ExecuteAsync("ACL", "LOG", "RESET");

        await using var world = await DomainWorld.CreateAsync(postgres, mongo, shared, database, new()
        {
            ["ConnectionStrings:Redis"] = fixture.Workers,
            ["Redis:Streams:DomainStreamKey"] = null,
            ["Redis:Streams:OccupancyStreamKey"] = null,
            ["Projection:GroupName"] = null,
            ["Republisher:Interval"] = "00:00:01",
            ["OutboxReconciler:Interval"] = "00:00:01",
            // The rebuild runs too, as parking_workers: it must find the state missing.
            ["Rebuild:Enabled"] = "true",
        });
        await admin.KeyDeleteAsync("state:ready");
        using var host = world.BuildHost();
        await using var factory = new ApiFactory(postgres, mongo, shared);
        await using var api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Redis", fixture.Api);
            builder.UseSetting("ConnectionStrings:Postgres", database.AppConnectionString);
            builder.UseSetting("Mongo:Database", world.MongoDatabase);
        });
        await host.StartAsync(Ct);
        try
        {
            using var operatorClient = Client(api, factory, "ParkOperator");
            var parkId = await OperatorApi.CreateParkAsync(operatorClient, Ct);
            using var slotResponse = await operatorClient.PostAsJsonAsync("/api/v1/slots", new { parkId, code = "ACL-1", vehicleType = "Car" }, Ct);
            var slotId = (await OperatorApi.CreatedAsync(slotResponse, Ct)).GetProperty("id").GetGuid();
            using var sensorResponse = await operatorClient.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, Ct);
            var sensorId = (await OperatorApi.CreatedAsync(sensorResponse, Ct)).GetProperty("id").GetGuid();

            // outbox -> workers (publisher, configuration projector, Lua script) -> Redis
            await WaitAsync(async () => (await admin.HashGetAsync($"slot:{slotId}", "parkId")).HasValue, "the slot configuration did not reach Redis");
            await WaitAsync(async () => await admin.KeyExistsAsync("state:ready"), "the rebuild did not mark the state ready");

            using var sensor = Client(api, factory, "Sensor");
            var eventId = Guid.CreateVersion7();
            var body = IngestionApi.EventJson(eventId, sensorId, slotId, "occupied", IngestionApi.Utc(DateTimeOffset.UtcNow.AddSeconds(-2)));
            using var accepted = await IngestionApi.PostRawAsync(sensor, body, Ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            await WaitAsync(async () => (await admin.HashGetAsync($"slot:{slotId}", "eventId")).ToString() == eventId.ToString(), "the event was not projected");

            using var driver = Client(api, factory, "Driver");
            using var availability = await driver.GetAsync($"/api/v1/availability?parkId={parkId}", Ct);
            Assert.Equal(HttpStatusCode.OK, availability.StatusCode);
            using var nearby = await driver.GetAsync("/api/v1/parks/nearby?lat=38.7107&lon=-9.1366&radiusM=1000", Ct);
            Assert.Equal(HttpStatusCode.OK, nearby.StatusCode);

            // Let the republisher and the reconciler run their Redis commands a few times.
            await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        }
        finally
        {
            await host.StopAsync(Ct);
        }

        var denied = await DeniedAsync();
        Assert.True(denied.Count == 0, $"Redis denied commands to the application users: {string.Join("; ", denied)}");
    }

    [Theory]
    [InlineData("api", "HSET", "slot:probe", "state", "occupied")]
    [InlineData("api", "DEL", "stream:occupancy")]
    [InlineData("api", "XADD", "stream:domain", "*", "a", "b")]
    [InlineData("api", "XREADGROUP", "GROUP", "g", "c", "STREAMS", "stream:occupancy", ">")]
    [InlineData("api", "SUBSCRIBE", "occupancy.changed")]
    [InlineData("api", "SET", "state:ready", "1")]
    [InlineData("api", "GEOADD", "geo:parks", "-9.1", "38.7", "intruder")]
    [InlineData("api", "HSET", "park:probe", "name", "intruder")]
    [InlineData("api", "FLUSHALL")]
    [InlineData("api", "CONFIG", "GET", "*")]
    [InlineData("workers", "SET", "other-key", "1")]
    [InlineData("workers", "XADD", "unrelated-stream", "*", "a", "b")]
    [InlineData("workers", "PUBLISH", "other.channel", "x")]
    [InlineData("workers", "FLUSHALL")]
    [InlineData("workers", "CONFIG", "GET", "*")]
    [InlineData("workers", "KEYS", "*")]
    public async Task Command_OutsideTheUsersPermissions_IsDeniedByRedis(string user, params string[] command)
    {
        var connectionString = user == "api" ? fixture.Api : fixture.Workers;
        // The application's own options, except that the commands under test must reach the server: with the
        // library's command map they would be refused client-side, which proves nothing about Redis.
        var options = RedisOptionsFactory.Create(connectionString, tlsCaFile: null);
        options.AllowAdmin = true;
        options.CommandMap = CommandMap.Default;
        await using var connection = await ConnectionMultiplexer.ConnectAsync(options);

        var error = await Assert.ThrowsAsync<RedisServerException>(() =>
            connection.GetDatabase().ExecuteAsync(command[0], [.. command[1..]]));

        Assert.StartsWith("NOPERM", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The commands Redis denied since <c>ACL LOG RESET</c>, as "user command (reason)".</summary>
    private async Task<List<string>> DeniedAsync()
    {
        var log = (RedisResult[])(await fixture.Admin.GetServers().Single().ExecuteAsync("ACL", "LOG"))!;
        return [.. log.Select(entry =>
        {
            var fields = (RedisResult[])entry!;
            var values = Enumerable.Range(0, fields.Length / 2).ToDictionary(i => fields[2 * i].ToString()!, i => fields[(2 * i) + 1].ToString()!);
            return $"{values["username"]} {values["object"]} ({values["reason"]})";
        })];
    }

    private static async Task WaitAsync(Func<Task<bool>> condition, string failure)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, failure);
            await Task.Delay(100, Ct);
        }
    }

    private static HttpClient Client(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api, ApiFactory factory, string role)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create([role]));
        return client;
    }
}
