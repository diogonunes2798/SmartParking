extern alias workers;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// The API and the workers on a stream key, consumer group and MongoDB database of their own, so
/// tests that run in parallel never consume or republish each other's events. The projector runs only
/// when a test calls it (its hosted service is not started).
/// </summary>
internal sealed class ProjectionWorld : IAsyncDisposable
{
    private readonly ApiFactory factory;
    private readonly PostgresFixture postgres;
    private readonly MongoFixture mongo;
    private readonly string redisConnectionString;
    private readonly IConnectionMultiplexer redisConnection;
    private readonly List<ServiceProvider> projectors = [];
    private int sequence;

    public ProjectionWorld(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
        : this(postgres, mongo, redis, redis.ConnectionString, redis.Connection)
    {
    }

    /// <summary>A world on another Redis (a container a test may pause), for the API, the seeding and the workers.</summary>
    public ProjectionWorld(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, string redisConnectionString, IConnectionMultiplexer redisConnection)
    {
        (this.postgres, this.mongo, this.redisConnectionString, this.redisConnection) = (postgres, mongo, redisConnectionString, redisConnection);
        factory = new ApiFactory(postgres, mongo, redis);
        Api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Redis:Streams:OccupancyStreamKey", StreamKey)
            .UseSetting("Mongo:Database", Database)
            .UseSetting("Redis:Availability:ReadyKey", ReadyKey)
            .UseSetting("ConnectionStrings:Redis", redisConnectionString));
    }

    /// <summary>The workers' clock; it starts at the real time, like the API's, which stamps receivedAt.</summary>
    public FakeTimeProvider WorkerClock { get; } = new(DateTimeOffset.UtcNow);

    public string StreamKey { get; } = $"stream:occupancy:test:{Guid.CreateVersion7():N}";

    /// <summary>The <c>state:ready</c> marker of this world, which a test sets as the rebuild (F5) will.</summary>
    public string ReadyKey { get; } = $"state:ready:test:{Guid.CreateVersion7():N}";

    public string Group { get; } = $"projectors-{Guid.CreateVersion7():N}";

    /// <summary>A MongoDB database of its own: the republisher scans every pending event of its database.</summary>
    public string Database { get; } = $"projection_{Guid.CreateVersion7():N}";

    public WebApplicationFactory<Program> Api { get; }

    public ApiFactory Factory => factory;

    /// <summary>The active sensor of each slot a test created.</summary>
    public Dictionary<Guid, Guid> Sensors { get; } = [];

    public IDatabase Redis => redisConnection.GetDatabase();

    public IMongoCollection<BsonDocument> Events => mongo.Client.GetDatabase(Database).GetCollection<BsonDocument>("occupancy_events");

    public int NextSequence() => Interlocked.Increment(ref sequence);

    public HttpClient DriverClient()
    {
        var client = Api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create(["Driver"]));
        return client;
    }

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
    public OccupancyProjector Projector(string consumer = "projector-1", string? mongoConnection = null, TimeSpan? claimMinIdle = null) =>
        WorkerServices(
            new()
            {
                ["Projection:ConsumerName"] = consumer,
                ["Projection:ClaimMinIdle"] = (claimMinIdle ?? TimeSpan.FromSeconds(30)).ToString("c"),
            },
            mongoConnection).GetRequiredService<OccupancyProjector>();

    /// <summary>The republisher of a Workers host on the world's stream and group, with <see cref="WorkerClock"/>.</summary>
    public OccupancyRepublisher Republisher(int batchSize = 100, long maxBacklog = 1000) =>
        WorkerServices(new()
        {
            ["Republisher:BatchSize"] = batchSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Republisher:MaxBacklog"] = maxBacklog.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }).GetRequiredService<OccupancyRepublisher>();

    /// <summary>Lets a test add services to the Workers host (an exporter for the real telemetry registration).</summary>
    public Action<IServiceCollection>? ConfigureWorkers { get; set; }

    public ServiceProvider WorkerServices(Dictionary<string, string?> settings, string? mongoConnection = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = postgres.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongoConnection ?? mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redisConnectionString,
            ["Redis:Streams:OccupancyStreamKey"] = StreamKey,
            ["Mongo:Database"] = Database,
            ["Projection:GroupName"] = Group,
            ["Projection:ClaimInterval"] = "00:00:00",
        };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        // Registered after AddWorkers: the last registration of TimeProvider wins.
        var collection = new ServiceCollection().AddLogging().AddWorkers(configuration).AddSingleton<TimeProvider>(WorkerClock);
        ConfigureWorkers?.Invoke(collection);
        var services = collection.BuildServiceProvider();
        projectors.Add(services);
        return services;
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
        var stored = await Events.Find(new BsonDocument("_id", new BsonBinaryData(eventId, GuidRepresentation.Standard))).FirstOrDefaultAsync(ct);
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
