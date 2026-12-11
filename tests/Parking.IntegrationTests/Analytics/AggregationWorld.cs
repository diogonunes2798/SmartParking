extern alias workers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Driver;
using Npgsql;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Fixtures;
using workers::Parking.Workers.Composition;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// The Workers host's aggregation on a PostgreSQL and a MongoDB database of its own (the aggregator
/// reads every slot and every event, and keeps one watermark per database), with a controllable
/// clock. No hosted service runs: a test calls the aggregator.
/// </summary>
internal sealed class AggregationWorld : IAsyncDisposable
{
    private readonly ServiceProvider workers;

    private AggregationWorld(ServiceProvider workers, FakeTimeProvider clock, string mongoDatabase) =>
        (this.workers, Clock, MongoDatabase) = (workers, clock, mongoDatabase);

    public FakeTimeProvider Clock { get; }

    public string MongoDatabase { get; }

    public IServiceProvider Services => workers;

    public OccupancyAggregator Aggregator => workers.GetRequiredService<OccupancyAggregator>();

    public IAnalyticsProbe Probe => workers.GetService<NpgsqlDataSource>() is { } relational
        ? new PostgresAnalyticsProbe(relational)
        : new MongoAnalyticsProbe(workers.GetRequiredService<IMongoDatabase>());

    public static async Task<AggregationWorld> CreateAsync(
        PostgresFixture postgres,
        MongoFixture mongo,
        RedisFixture redis,
        DateTimeOffset now,
        string postgresOptions = "",
        Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configure = null,
        string variant = "H")
    {
        var name = $"aggregation_{Guid.CreateVersion7():N}";
        var connectionString = variant switch
        {
            "H" => await postgres.CreateMigratedDatabaseAsync(name, TestContext.Current.CancellationToken),
            "VPG" => await postgres.CreateMonolithicDatabaseAsync(name, TestContext.Current.CancellationToken),
            _ => string.Empty,
        };
        var values = new Dictionary<string, string?>
        {
            ["Persistence:Variant"] = variant,
            ["ConnectionStrings:Postgres"] = connectionString + postgresOptions,
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["ConnectionStrings:Redis"] = redis.ConnectionString,
            ["Mongo:Database"] = name,
        };
        foreach (var (key, value) in settings ?? [])
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var clock = new FakeTimeProvider(now);
        var collection = new ServiceCollection()
            .AddLogging()
            .AddWorkers(configuration)
            .AddSingleton<TimeProvider>(clock);
        configure?.Invoke(collection);
        var services = collection.BuildServiceProvider();
        if (variant == "VMG")
        {
            // No host runs the index worker here, and the lifecycle's selection hints one of them.
            await services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        }

        return new AggregationWorld(services, clock, name);
    }

    /// <summary>A park with its zone and one slot per entry (vehicle type, active).</summary>
    public async Task<(Park Park, List<ParkingSlot> Slots)> SeedAsync(params (VehicleType Type, bool Active)[] slots)
    {
        var ct = TestContext.Current.CancellationToken;
        var park = Park.Create("Baixa", new GeoLocation(38.7107, -9.1366), 100, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7());
        var created = slots.Select((slot, index) =>
        {
            var entity = ParkingSlot.Create(park.Id, $"S-{index}", slot.Type);
            if (!slot.Active)
            {
                entity.Update(park.Id, entity.Code, slot.Type, isActive: false);
            }

            return entity;
        }).ToList();

        await using var scope = workers.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IParkRepository>().Add(park);
        created.ForEach(scope.ServiceProvider.GetRequiredService<ISlotRepository>().Add);
        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        return (park, created);
    }

    /// <summary>Stores an event as the ingestion does, received at the clock's instant.</summary>
    public async Task<AppendOutcome> AppendAsync(Guid parkId, Guid zoneId, Guid slotId, string type, DateTimeOffset occurredAt, Guid? eventId = null) =>
        await workers.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            new OccupancyEvent(
                eventId ?? Guid.CreateVersion7(), Guid.CreateVersion7(), slotId, parkId, zoneId, type,
                occurredAt, Clock.GetUtcNow(), null, null),
            TestContext.Current.CancellationToken);

    /// <summary>(period, occupied seconds, available seconds, transitions) of one slot at one level, in period order.</summary>
    public Task<List<(DateTimeOffset Period, decimal Occupied, decimal Available, int Transitions)>> RowsAsync(string level, Guid slotId) =>
        Probe.RowsAsync(level, slotId);

    /// <summary>The stored rates of one slot at one level, in period order, to six decimals.</summary>
    public Task<List<decimal>> RatesAsync(string level, Guid slotId) => Probe.RatesAsync(level, slotId);

    /// <summary>Every row of every level, as text, to compare two runs.</summary>
    public Task<List<string>> DumpAsync() => Probe.DumpAsync();

    public Task<(Guid ParkId, Guid ZoneId, string VehicleType)> DimensionsAsync(string level, Guid slotId) => Probe.DimensionsAsync(level, slotId);

    public ValueTask DisposeAsync() => workers.DisposeAsync();
}
