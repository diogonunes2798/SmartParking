extern alias workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;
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

    private NpgsqlDataSource DataSource => workers.GetRequiredService<NpgsqlDataSource>();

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
        var connectionString = variant == "H"
            ? await postgres.CreateMigratedDatabaseAsync(name, TestContext.Current.CancellationToken)
            : await postgres.CreateMonolithicDatabaseAsync(name, TestContext.Current.CancellationToken);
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
        return new AggregationWorld(collection.BuildServiceProvider(), clock, name);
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
    public async Task<List<(DateTimeOffset Period, decimal Occupied, decimal Available, int Transitions)>> RowsAsync(string level, Guid slotId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = DataSource.CreateCommand(
            $"SELECT period_start, occupied_seconds, available_seconds, transitions FROM analytics.occupancy_{level} WHERE slot_id = $1 ORDER BY period_start");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<(DateTimeOffset, decimal, decimal, int)>();
        while (await reader.ReadAsync(ct))
        {
            rows.Add((reader.GetFieldValue<DateTimeOffset>(0).ToUniversalTime(), reader.GetDecimal(1), reader.GetDecimal(2), reader.GetInt32(3)));
        }

        return rows;
    }

    /// <summary>The stored rates of one slot at one level, in period order, to six decimals.</summary>
    public async Task<List<decimal>> RatesAsync(string level, Guid slotId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = DataSource.CreateCommand(
            $"SELECT round(rate, 6) FROM analytics.occupancy_{level} WHERE slot_id = $1 ORDER BY period_start");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rates = new List<decimal>();
        while (await reader.ReadAsync(ct))
        {
            rates.Add(reader.GetDecimal(0));
        }

        return rates;
    }

    /// <summary>Every row of every level, as text, to compare two runs.</summary>
    public async Task<List<string>> DumpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var dump = new List<string>();
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            await using var command = DataSource.CreateCommand(
                $"SELECT t::text FROM analytics.occupancy_{level} AS t ORDER BY period_start, slot_id");
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                dump.Add($"{level} {reader.GetString(0)}");
            }
        }

        return dump;
    }

    public async Task<(Guid ParkId, Guid ZoneId, string VehicleType)> DimensionsAsync(string level, Guid slotId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = DataSource.CreateCommand(
            $"SELECT DISTINCT park_id, zone_id, vehicle_type FROM analytics.occupancy_{level} WHERE slot_id = $1");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        Assert.True(await reader.ReadAsync(ct));
        var dimensions = (reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2));
        Assert.False(await reader.ReadAsync(ct), "more than one set of dimensions");
        return dimensions;
    }

    public async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter);
        }

        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    public ValueTask DisposeAsync() => workers.DisposeAsync();
}
