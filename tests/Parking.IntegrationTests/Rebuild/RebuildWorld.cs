extern alias workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Parking.Application.DomainProjection;
using Parking.Application.Ingestion;
using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Projection;
using Parking.Application.Rebuild;
using Parking.Application.Republishing;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Rebuild;

/// <summary>
/// The Workers host on a PostgreSQL and a MongoDB database of its own and on the class's own Redis,
/// with the production key names. Changes go the real way: repositories and outbox as a command
/// does, then the publisher, the projectors and the republisher. The rebuild's hosted service is off;
/// tests call the rebuilder. The reconciler's age is one hour, so only the rebuild's age of zero can
/// republish what a test just published.
/// </summary>
internal sealed class RebuildWorld : IAsyncDisposable
{
    private readonly RebuildRedisFixture redis;
    private readonly ServiceProvider services;

    private RebuildWorld(RebuildRedisFixture redis, ServiceProvider services, FakeTimeProvider clock) =>
        (this.redis, this.services, Clock) = (redis, services, clock);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public FakeTimeProvider Clock { get; }

    public IServiceProvider Services => services;

    public IDatabase Redis => redis.Connection.GetDatabase();

    public AvailabilityRebuilder Rebuilder => services.GetRequiredService<AvailabilityRebuilder>();

    public NpgsqlDataSource DataSource => services.GetRequiredService<NpgsqlDataSource>();

    public string MongoDatabase { get; private init; } = string.Empty;

    /// <summary>The application role's connection to this world's database, for an API on the same stores.</summary>
    public string PostgresConnectionString { get; private init; } = string.Empty;

    public static async Task<RebuildWorld> CreateAsync(
        PostgresFixture postgres,
        MongoFixture mongo,
        RebuildRedisFixture redis,
        Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configure = null)
    {
        await redis.LoseAsync();
        var name = $"rebuild_{Guid.CreateVersion7():N}";
        var values = new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = await postgres.CreateMigratedDatabaseAsync(name, Ct),
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Mongo:Database"] = name,
            ["Rebuild:Enabled"] = "false",
            ["OutboxReconciler:Age"] = "01:00:00",
            ["Republisher:Age"] = "00:00:01",
            ["Projection:ClaimInterval"] = "00:00:00",
            ["DomainProjection:ClaimInterval"] = "00:00:00",
        };
        foreach (var (key, value) in settings ?? [])
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var collection = new ServiceCollection().AddLogging().AddWorkers(configuration).AddSingleton<TimeProvider>(clock);
        configure?.Invoke(collection);
        var services = collection.BuildServiceProvider();
        await services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(Ct);
        return new RebuildWorld(redis, services, clock) { MongoDatabase = name, PostgresConnectionString = values["ConnectionStrings:Postgres"]! };
    }

    public async Task<Park> AddParkAsync(Guid? zoneId = null)
    {
        var park = Park.Create("Baixa", new GeoLocation(38.7107, -9.1366), 100, ParkType.Garage, Guid.CreateVersion7(), zoneId ?? Guid.CreateVersion7());
        await CommitAsync(scope =>
        {
            scope.GetRequiredService<IParkRepository>().Add(park);
            scope.GetRequiredService<IOutbox>().Enqueue(ParkChanged.From(park, Clock.GetUtcNow()));
            return Task.CompletedTask;
        });
        return park;
    }

    public async Task<ParkingSlot> AddSlotAsync(Park park, VehicleType type = VehicleType.Car)
    {
        var slot = ParkingSlot.Create(park.Id, $"S-{Guid.CreateVersion7():N}"[..30], type);
        await CommitAsync(scope =>
        {
            scope.GetRequiredService<ISlotRepository>().Add(slot);
            scope.GetRequiredService<IOutbox>().Enqueue(SlotChanged.From(slot, park.ZoneId, Clock.GetUtcNow()));
            return Task.CompletedTask;
        });
        return slot;
    }

    public Task SetActiveAsync(Park park, Guid slotId, bool active) => CommitAsync(async scope =>
    {
        var slot = (await scope.GetRequiredService<ISlotRepository>().GetForUpdateAsync(slotId, Ct))!;
        slot.Update(slot.ParkId, slot.Code, slot.VehicleType, active);
        scope.GetRequiredService<IOutbox>().Enqueue(SlotChanged.From(slot, park.ZoneId, Clock.GetUtcNow()));
    });

    public Task PayAsync(Park park, Guid slotId, decimal amount) => CommitAsync(scope =>
    {
        scope.GetRequiredService<IOutbox>().Enqueue(new SessionPaid(
            Guid.CreateVersion7(), Clock.GetUtcNow(), Guid.CreateVersion7(), Guid.CreateVersion7(), slotId,
            amount, Clock.GetUtcNow(), park.Id, park.ZoneId, VehicleType.Car));
        return Task.CompletedTask;
    });

    /// <summary>Stores an event as the ingestion does; it stays pending until the republisher and the projector run.</summary>
    public async Task<Guid> EventAsync(
        Park park, Guid slotId, string type, DateTimeOffset occurredAt, Guid? id = null, string? sensorType = null, string? metadata = null)
    {
        var eventId = id ?? Guid.CreateVersion7();
        await services.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            new OccupancyEvent(eventId, Guid.CreateVersion7(), slotId, park.Id, park.ZoneId, type, occurredAt, Clock.GetUtcNow(), sensorType, metadata), Ct);
        return eventId;
    }

    /// <summary>An event now on a slot known only by its ids, as one created through the API.</summary>
    public Task EventOnSlotAsync(Guid parkId, Guid slotId, string type) =>
        services.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            new OccupancyEvent(
                Guid.CreateVersion7(), Guid.CreateVersion7(), slotId, parkId, Guid.CreateVersion7(), type, Clock.GetUtcNow(), Clock.GetUtcNow(), null, null),
            Ct);

    public async Task PublishAsync()
    {
        int leased;
        do
        {
            await using var scope = services.CreateAsyncScope();
            leased = (await scope.ServiceProvider.GetRequiredService<OutboxPublisher>().PublishPendingAsync(Ct)).Leased;
        }
        while (leased > 0);

        // Time passes after publishing, as it does outside a test.
        Clock.Advance(TimeSpan.FromSeconds(1));
    }

    public async Task DrainDomainAsync()
    {
        var configuration = services.GetRequiredService<ConfigurationProjector>();
        var revenue = services.GetRequiredService<RevenueProjector>();
        while ((await configuration.ProjectAsync(Ct)).Read + (await revenue.ProjectAsync(Ct)).Pass.Read > 0)
        {
        }
    }

    public async Task DrainOccupancyAsync()
    {
        Clock.Advance(TimeSpan.FromSeconds(2));
        await services.GetRequiredService<OccupancyRepublisher>().RepublishAsync(Ct);
        var projector = services.GetRequiredService<OccupancyProjector>();
        while ((await projector.ProjectAsync(Ct)).Read > 0)
        {
        }
    }

    public async Task SettleAsync()
    {
        await PublishAsync();
        await DrainDomainAsync();
        await DrainOccupancyAsync();
    }

    public Task<bool> IsReadyAsync() => Redis.KeyExistsAsync("state:ready");

    /// <summary>
    /// Every key of the availability state with its content, as a reader sees it: a counter at zero
    /// and a counter never written are the same answer, so zeros are left out.
    /// </summary>
    public async Task<SortedDictionary<string, string>> DumpAsync()
    {
        var dump = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var server = redis.Connection.GetServer(redis.Connection.GetEndPoints()[0]);
        foreach (var pattern in (string[])["slot:*", "free:*", "park:*", "slots:park:*", "parks:operator:*", "geo:parks"])
        {
            foreach (var key in server.Keys(pattern: pattern))
            {
                var parts = await Redis.KeyTypeAsync(key) switch
                {
                    RedisType.Hash => (await Redis.HashGetAllAsync(key))
                        .Where(entry => !((string)key!).StartsWith("free:", StringComparison.Ordinal) || entry.Value != "0")
                        .Select(entry => $"{entry.Name}={entry.Value}"),
                    RedisType.Set => (await Redis.SetMembersAsync(key)).Select(member => member.ToString()),
                    RedisType.SortedSet => (await Redis.SortedSetRangeByRankWithScoresAsync(key)).Select(entry => $"{entry.Element}={entry.Score:R}"),
                    var other => throw new InvalidOperationException($"Unexpected {other} at {key}."),
                };
                var content = string.Join(';', parts.Order(StringComparer.Ordinal));
                if (content.Length > 0)
                {
                    dump[key!] = content;
                }
            }
        }

        return dump;
    }

    public async Task<long> FreeCarsAsync(Guid parkId) => (long)(await Redis.HashGetAsync($"free:park:{parkId}", "Car"));

    public async Task<string?> SlotStateAsync(Guid slotId) => await Redis.HashGetAsync($"slot:{slotId}", "state");

    public async Task<decimal> RevenueAsync(Guid slotId)
    {
        await using var command = DataSource.CreateCommand("SELECT coalesce(sum(amount), 0) FROM analytics.revenue_month WHERE slot_id = $1");
        command.Parameters.AddWithValue(slotId);
        return (decimal)(await command.ExecuteScalarAsync(Ct))!;
    }

    public ValueTask DisposeAsync() => services.DisposeAsync();

    private async Task CommitAsync(Func<IServiceProvider, Task> change)
    {
        await using var scope = services.CreateAsyncScope();
        await change(scope.ServiceProvider);
        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct)).IsCommitted);
    }
}
