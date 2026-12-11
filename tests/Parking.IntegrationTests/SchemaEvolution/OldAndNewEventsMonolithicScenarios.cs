extern alias workers;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Ingestion;
using Parking.Application.Lifecycle;
using Parking.Domain.Common;
using Parking.Domain.Slots;
using Parking.IntegrationTests.Analytics;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.SchemaEvolution;

/// <summary>
/// Scenario I2 in the variants without a bus: events with and without a sensor type or metadata, old and recent, are read by
/// every reader there is (the state written with them, the aggregation and the archive). There is no
/// republisher or rebuild in this variant.
/// </summary>
public abstract class OldAndNewEventsMonolithicScenarios(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    protected abstract string Variant { get; }

    private const string Magnetic = """{"temperatureC":18.2}""";
    private const string Multi = """{"co2Ppm":520,"counter":5000000000,"air":{"pm25":[1,2.5,null,true]},"note":"ção"}""";

    private static readonly DateTimeOffset Now = new(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "I2")]
    public async Task EveryReader_OldAndNewEventShapes_ReadsThemWithoutErrors()
    {
        var directory = Directory.CreateTempSubdirectory("parking-i2-").FullName;
        await using var world = await AggregationWorld.CreateAsync(
            postgres, mongo, redis, Now, variant: Variant,
            settings: new() { ["Lifecycle:Enabled"] = "true", ["Lifecycle:ArchiveDirectory"] = directory });
        var (park, slots) = await world.SeedAsync((VehicleType.Car, true), (VehicleType.Car, true));
        var (first, second) = (slots[0].Id, slots[1].Id);
        var old = new DateTimeOffset(Now.UtcDateTime.Date.AddDays(-120).AddHours(10), TimeSpan.Zero);
        var shapes = new Dictionary<Guid, (string? SensorType, string? Metadata)>();
        var store = world.Services.GetRequiredService<IOccupancyEventStore>();

        async Task AddAsync(Guid slot, string type, DateTimeOffset at, string? sensorType, string? metadata)
        {
            var id = Guid.CreateVersion7();
            var outcome = await store.AppendAsync(
                new OccupancyEvent(id, Guid.CreateVersion7(), slot, park.Id, park.ZoneId, type, at, world.Clock.GetUtcNow(), sensorType, metadata), Ct);
            Assert.Equal(AppendOutcome.Accepted, outcome);
            shapes[id] = (sensorType, metadata);
        }

        // 120 days ago: occupied for half an hour, then free, each shape once; and recent events.
        await AddAsync(first, "occupied", old, null, null);
        await AddAsync(first, "free", old.AddMinutes(30), "multi-v2", Multi);
        await AddAsync(first, "occupied", old.AddHours(2), "magnetic-v1", Magnetic);
        await AddAsync(second, "occupied", old, "multi-v2", Multi);
        await AddAsync(second, "free", old.AddHours(1), "magnetic-v1", null);
        await AddAsync(first, "free", Now.AddMinutes(-30), "magnetic-v1", Magnetic);
        await AddAsync(second, "occupied", Now.AddMinutes(-20), "multi-v2", Multi);
        await AddAsync(second, "occupied", Now.AddMinutes(-10), null, null);

        world.Clock.Advance(TimeSpan.FromMinutes(10));
        await world.Aggregator.RunAsync(Ct);
        Assert.Equal(1800m, await OccupiedSecondsAsync(world, first, old));
        Assert.Equal(3600m, await OccupiedSecondsAsync(world, second, old));

        // Lifecycle: the three events before each slot's latest old one are archived, every field kept.
        world.Clock.Advance(TimeSpan.FromMinutes(10));
        await world.Aggregator.RunAsync(Ct);
        var run = await world.Services.GetRequiredService<LifecycleRunner>().RunAsync(Ct);
        Assert.Equal((3L, false), (run.Archived, run.VerificationFailed));
        var archived = Directory.GetFiles(directory, "*.ndjson.gz").SelectMany(Lines).ToList();
        Assert.Equal(3, archived.Count);
        foreach (var line in archived)
        {
            var (eventId, keptSensorType, keptMetadata) = ReadArchived(line);
            var (sensorType, metadata) = shapes[eventId];
            Assert.Equal(sensorType, keptSensorType);
            if (metadata is null)
            {
                Assert.Null(keptMetadata);
            }
            else
            {
                using var sent = JsonDocument.Parse(metadata);
                using var kept = JsonDocument.Parse(keptMetadata!);
                Assert.True(JsonElement.DeepEquals(sent.RootElement, kept.RootElement), line);
            }
        }

        Directory.Delete(directory, recursive: true);
    }

    /// <summary>The id, sensor type and metadata of one line of the variant's archive.</summary>
    protected abstract (Guid EventId, string? SensorType, string? Metadata) ReadArchived(string line);

    private static async Task<decimal> OccupiedSecondsAsync(AggregationWorld world, Guid slotId, DateTimeOffset hour) =>
        (await world.RowsAsync("hour", slotId)).Single(row => row.Period == hour).Occupied;

    private static IEnumerable<string> Lines(string path)
    {
        using var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }
}
