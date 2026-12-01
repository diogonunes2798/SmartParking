extern alias workers;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Projection;
using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// The API and the projector of the Workers host on a stream key and consumer group of their
/// own, so tests that run in parallel never consume each other's events. The projector runs only
/// when a test calls it (its hosted service is not started).
/// </summary>
internal sealed class ProjectionWorld : IAsyncDisposable
{
    private readonly ApiFactory factory;
    private readonly PostgresFixture postgres;
    private readonly MongoFixture mongo;
    private readonly RedisFixture redis;
    private readonly List<ServiceProvider> projectors = [];
    private int sequence;

    public ProjectionWorld(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    {
        (this.postgres, this.mongo, this.redis) = (postgres, mongo, redis);
        factory = new ApiFactory(postgres, mongo, redis);
        Api = factory.WithWebHostBuilder(builder => builder.UseSetting("Redis:Streams:OccupancyStreamKey", StreamKey));
    }

    public string StreamKey { get; } = $"stream:occupancy:test:{Guid.CreateVersion7():N}";

    public string Group { get; } = $"projectors-{Guid.CreateVersion7():N}";

    public WebApplicationFactory<Program> Api { get; }

    public ApiFactory Factory => factory;

    /// <summary>The active sensor of each slot a test created.</summary>
    public Dictionary<Guid, Guid> Sensors { get; } = [];

    public IDatabase Redis => redis.Connection.GetDatabase();

    public IMongoCollection<BsonDocument> Events => IngestionApi.Collection(mongo, "occupancy_events");

    public int NextSequence() => Interlocked.Increment(ref sequence);

    public HttpClient SensorClient()
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create(["Sensor"]));
        return client;
    }

    public HttpClient OperatorClient()
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create(["ParkOperator"]));
        return client;
    }

    /// <summary>A projector of the Workers host; each call builds a separate instance (a separate process).</summary>
    public OccupancyProjector Projector(string consumer = "projector-1", string? mongoConnection = null, TimeSpan? claimMinIdle = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongoConnection ?? mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Redis:Streams:OccupancyStreamKey"] = StreamKey,
            ["Projection:GroupName"] = Group,
            ["Projection:ConsumerName"] = consumer,
            ["Projection:ClaimMinIdle"] = (claimMinIdle ?? TimeSpan.FromSeconds(30)).ToString("c"),
            ["Projection:ClaimInterval"] = "00:00:00",
        }).Build();

        var services = new ServiceCollection().AddLogging().AddWorkers(configuration).BuildServiceProvider();
        projectors.Add(services);
        return services.GetRequiredService<OccupancyProjector>();
    }

    /// <summary>Runs passes until one reads nothing.</summary>
    public static async Task DrainAsync(OccupancyProjector projector, CancellationToken ct)
    {
        for (var pass = 0; pass < 100; pass++)
        {
            if ((await projector.ProjectAsync(ct)).Read == 0)
            {
                return;
            }
        }

        Assert.Fail("The projector did not drain the stream in 100 passes.");
    }

    /// <summary>Configures park, zone and an active Car slot in Redis directly (the configuration projector is step 10).</summary>
    public async Task ConfigureAsync(Guid parkId, Guid zoneId, Guid slotId, CancellationToken ct)
    {
        await OccupancyScript.ApplyParkAsync(Redis, new ParkConfiguration(parkId, 1, zoneId, Guid.Empty, "Baixa", 100, "Garage", 38.7107, -9.1366), ct);
        await OccupancyScript.ApplySlotAsync(Redis, new SlotConfiguration(slotId, 1, parkId, "Car", true), ct);
    }

    public async Task<long> PendingInGroupAsync() => (await Redis.StreamPendingAsync(StreamKey, Group)).PendingMessageCount;

    public async Task<bool> IsPendingAsync(Guid eventId, CancellationToken ct)
    {
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        Assert.NotNull(stored);
        return stored.TryGetValue("pending", out var pending) && pending.AsBoolean;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var services in projectors)
        {
            await services.DisposeAsync();
        }

        await Api.DisposeAsync();
        await factory.DisposeAsync();
    }
}
