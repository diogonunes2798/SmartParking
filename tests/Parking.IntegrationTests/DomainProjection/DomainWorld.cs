extern alias workers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Parking.Application.DomainProjection;
using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// The Workers host services on their own PostgreSQL database, domain and occupancy stream keys,
/// MongoDB database and a controllable clock. Nothing runs until a test calls it (no hosted
/// service is started), except in the end-to-end test, which builds a real host from
/// <see cref="Configuration"/>.
/// </summary>
internal sealed class DomainWorld : IAsyncDisposable
{
    private readonly PostgresFixture postgres;
    private readonly MongoFixture mongo;
    private readonly RedisFixture redis;
    private readonly DomainDatabase database;
    private readonly Dictionary<string, string?> settings;
    private ServiceProvider? workers;

    private DomainWorld(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database, Dictionary<string, string?>? settings)
    {
        (this.postgres, this.mongo, this.redis, this.database) = (postgres, mongo, redis, database);
        this.settings = settings ?? [];
    }

    /// <summary>A world on the shared database with nothing left in its outbox or inbox by earlier tests.</summary>
    public static async Task<DomainWorld> CreateAsync(
        PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database, Dictionary<string, string?>? settings = null)
    {
        var world = new DomainWorld(postgres, mongo, redis, database, settings);
        await using var command = world.Workers.GetRequiredService<NpgsqlDataSource>().CreateCommand("DELETE FROM messaging.inbox; DELETE FROM messaging.outbox;");
        await command.ExecuteNonQueryAsync(CancellationToken.None);
        return world;
    }

    public string DomainStream { get; } = $"stream:domain:test:{Guid.CreateVersion7():N}";

    public string OccupancyStream { get; } = $"stream:occupancy:test:{Guid.CreateVersion7():N}";

    public string MongoDatabase { get; } = $"domain_{Guid.CreateVersion7():N}";

    /// <summary>Starts at the real time; the publisher stamps published_at with it.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public IDatabase Redis => redis.Connection.GetDatabase();

    /// <summary>The configuration of the Workers host of this world (also used to build a real host).</summary>
    public IConfiguration Configuration => new ConfigurationBuilder().AddInMemoryCollection(Values()).Build();

    /// <summary>A real Workers host (not started) on this world's databases and streams, for tests that run its services.</summary>
    public IHost BuildHost()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], DisableDefaults = true });
        builder.Configuration.AddConfiguration(Configuration);
        builder.Services.AddLogging();
        builder.Services.AddWorkers(builder.Configuration);
        return builder.Build();
    }

    public ServiceProvider Workers => workers ??= new ServiceCollection()
        .AddLogging()
        .AddWorkers(Configuration)
        .AddSingleton<TimeProvider>(Clock)
        .BuildServiceProvider();

    public ConfigurationProjector Projector => Workers.GetRequiredService<ConfigurationProjector>();

    public RevenueProjector Revenue => Workers.GetRequiredService<RevenueProjector>();

    public OutboxReconciler Reconciler => Workers.GetRequiredService<OutboxReconciler>();

    /// <summary>Enqueues the events in one transaction, as a command would.</summary>
    public async Task EnqueueAsync(CancellationToken ct, params OutboxEvent[] events)
    {
        await using var scope = Workers.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        foreach (var outboxEvent in events)
        {
            outbox.Enqueue(outboxEvent);
        }

        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
    }

    /// <summary>Runs publisher passes until nothing is left to publish; returns the number published.</summary>
    public async Task<int> PublishAsync(CancellationToken ct)
    {
        var published = 0;
        while (true)
        {
            await using var scope = Workers.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<OutboxPublisher>().PublishPendingAsync(ct);
            published += result.Published;
            if (result.Leased == 0)
            {
                return published;
            }
        }
    }

    /// <summary>Runs the configuration projector's passes until one reads nothing.</summary>
    public async Task DrainConfigurationAsync(CancellationToken ct)
    {
        for (var pass = 0; pass < 100; pass++)
        {
            if ((await Projector.ProjectAsync(ct)).Read == 0)
            {
                return;
            }
        }

        Assert.Fail("The configuration projector did not drain the stream in 100 passes.");
    }

    /// <summary>Drains every consumer of the outbox (Q10).</summary>
    public async Task DrainProjectorAsync(CancellationToken ct)
    {
        await DrainConfigurationAsync(ct);
        for (var pass = 0; pass < 100; pass++)
        {
            if ((await Revenue.ProjectAsync(ct)).Pass.Read == 0)
            {
                return;
            }
        }

        Assert.Fail("The revenue projector did not drain the stream in 100 passes.");
    }

    public async Task<List<Guid>> InboxAsync(string consumer, CancellationToken ct)
    {
        var dataSource = Workers.GetRequiredService<NpgsqlDataSource>();
        await using var command = dataSource.CreateCommand("SELECT message_id FROM messaging.inbox WHERE consumer = $1");
        command.Parameters.AddWithValue(consumer);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    public async Task<List<Guid>> OutboxIdsAsync(CancellationToken ct)
    {
        var dataSource = Workers.GetRequiredService<NpgsqlDataSource>();
        await using var command = dataSource.CreateCommand("SELECT id FROM messaging.outbox");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    /// <summary>The occupancy_events collection of this world's MongoDB database.</summary>
    public MongoDB.Driver.IMongoCollection<MongoDB.Bson.BsonDocument> Events() =>
        mongo.Client.GetDatabase(MongoDatabase).GetCollection<MongoDB.Bson.BsonDocument>("occupancy_events");

    /// <summary>Outbox messages not yet published or not yet recorded by every consumer.</summary>
    public async Task<long> UndeliveredOutboxCountAsync(CancellationToken ct)
    {
        await using var command = Workers.GetRequiredService<NpgsqlDataSource>().CreateCommand(
            "SELECT count(*) FROM messaging.outbox o WHERE o.published_at IS NULL OR (SELECT count(*) FROM messaging.inbox i WHERE i.consumer = ANY($1) AND i.message_id = o.id) < cardinality($1)");
        command.Parameters.AddWithValue(OutboxConsumers.All.ToArray());
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }

    public async Task<long> StreamPendingAsync(string group = ConfigurationProjector.ConsumerName) =>
        (await Redis.StreamPendingAsync(DomainStream, group)).PendingMessageCount;

    public static ParkChanged Park(Guid parkId, long version, Guid zoneId, DateTimeOffset at) =>
        new(Guid.CreateVersion7(), at, parkId, "Baixa", 38.7107, -9.1366, 100, ParkType.Garage, Guid.CreateVersion7(), zoneId, version);

    public static SlotChanged Slot(Guid slotId, Guid parkId, Guid zoneId, long version, bool active, DateTimeOffset at) =>
        new(Guid.CreateVersion7(), at, slotId, parkId, zoneId, "S-1", VehicleType.Car, active, version);

    public async ValueTask DisposeAsync()
    {
        if (workers is not null)
        {
            await workers.DisposeAsync();
        }
    }

    private Dictionary<string, string?> Values()
    {
        var values = new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = database.AppConnectionString,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Mongo:Database"] = MongoDatabase,
            ["Redis:Streams:DomainStreamKey"] = DomainStream,
            ["Redis:Streams:OccupancyStreamKey"] = OccupancyStream,
            ["Projection:GroupName"] = $"projectors-{Guid.CreateVersion7():N}",
            ["DomainProjection:ClaimInterval"] = "00:00:00",
            ["OutboxReconciler:Age"] = "00:01:00",
            // A host built from these values would otherwise rebuild into the shared Redis.
            ["Rebuild:Enabled"] = "false",
        };
        foreach (var (key, value) in settings)
        {
            // A null value removes the key, so a setting falls back to its default (the production key names).
            if (value is null)
            {
                values.Remove(key);
            }
            else
            {
                values[key] = value;
            }
        }

        return values;
    }
}
