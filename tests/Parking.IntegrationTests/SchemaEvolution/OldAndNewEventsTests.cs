using System.IO.Compression;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Analytics;
using Parking.Application.Lifecycle;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Rebuild;

namespace Parking.IntegrationTests.SchemaEvolution;

/// <summary>
/// I2 (spec section 12): old and new events are read without errors. One collection holds events
/// without sensorType or metadata, magnetic-v1 ones and a new sensor type with new fields of several
/// BSON types, and every reader of occupancy_events runs over it: republisher and projector,
/// aggregation, rebuild, and lifecycle selection and archive.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OldAndNewEventsTests(PostgresFixture postgres, MongoFixture mongo, RebuildRedisFixture redis)
    : IClassFixture<RebuildRedisFixture>
{
    private const string Magnetic = """{"temperatureC":18.2}""";
    private const string Multi = """{"co2Ppm":520,"counter":5000000000,"air":{"pm25":[1,2.5,null,true]},"note":"ção"}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "I2")]
    public async Task EveryReader_OldAndNewEventShapes_ReadsThemWithoutErrors()
    {
        var directory = Directory.CreateTempSubdirectory("parking-i2-").FullName;
        await using var world = await RebuildWorld.CreateAsync(
            postgres, mongo, redis, new() { ["Lifecycle:Enabled"] = "true", ["Lifecycle:ArchiveDirectory"] = directory });
        var park = await world.AddParkAsync();
        var (first, second) = ((await world.AddSlotAsync(park)).Id, (await world.AddSlotAsync(park)).Id);
        var now = world.Clock.GetUtcNow();
        var old = new DateTimeOffset(now.UtcDateTime.Date.AddDays(-120).AddHours(10), TimeSpan.Zero);
        var shapes = new Dictionary<Guid, (string? SensorType, string? Metadata)>();

        async Task AddAsync(Guid slot, string type, DateTimeOffset at, string? sensorType, string? metadata) =>
            shapes[await world.EventAsync(park, slot, type, at, sensorType: sensorType, metadata: metadata)] = (sensorType, metadata);

        // 120 days ago: occupied for half an hour, then free, each shape once; and recent events.
        await AddAsync(first, "occupied", old, null, null);
        await AddAsync(first, "free", old.AddMinutes(30), "multi-v2", Multi);
        await AddAsync(first, "occupied", old.AddHours(2), "magnetic-v1", Magnetic);
        await AddAsync(second, "occupied", old, "multi-v2", Multi);
        await AddAsync(second, "free", old.AddHours(1), "magnetic-v1", null);
        await AddAsync(first, "free", now.AddMinutes(-30), "magnetic-v1", Magnetic);
        await AddAsync(second, "occupied", now.AddMinutes(-20), "multi-v2", Multi);
        await AddAsync(second, "occupied", now.AddMinutes(-10), null, null);

        // Republisher (reads every pending event back) and projector.
        await world.SettleAsync();
        Assert.Equal("free", await world.SlotStateAsync(first));
        Assert.Equal("occupied", await world.SlotStateAsync(second));

        // Rebuild.
        var before = await world.DumpAsync();
        await redis.LoseAsync();
        Assert.True((await world.Rebuilder.RunAsync(Ct))!.Completed);
        Assert.Equal(before, await world.DumpAsync());

        // Aggregation.
        world.Clock.Advance(TimeSpan.FromMinutes(10));
        await world.Services.GetRequiredService<OccupancyAggregator>().RunAsync(Ct);
        Assert.Equal(1800m, await OccupiedSecondsAsync(world, first, old));
        Assert.Equal(3600m, await OccupiedSecondsAsync(world, second, old));

        // Lifecycle: the three events before each slot's latest one are archived, every field kept.
        world.Clock.Advance(TimeSpan.FromMinutes(10));
        await world.Services.GetRequiredService<OccupancyAggregator>().RunAsync(Ct);
        var run = await world.Services.GetRequiredService<LifecycleRunner>().RunAsync(Ct);
        Assert.Equal((3L, false), (run.Archived, run.VerificationFailed));
        var archived = Directory.GetFiles(directory, "*.ndjson.gz").SelectMany(Lines).ToList();
        Assert.Equal(3, archived.Count);
        var stored = mongo.Client.GetDatabase(world.MongoDatabase).GetCollection<BsonDocument>("occupancy_events");
        foreach (var line in archived)
        {
            var (sensorType, metadata) = shapes[line["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard)];
            Assert.Equal(sensorType, line.TryGetValue("sensorType", out var type) ? type.AsString : null);
            Assert.Equal(metadata is null ? null : BsonDocument.Parse(metadata), line.TryGetValue("metadata", out var fields) ? fields : null);
        }

        Assert.Equal(shapes.Count, await stored.CountDocumentsAsync(new BsonDocument(), cancellationToken: Ct));
        Directory.Delete(directory, recursive: true);
    }

    private static async Task<decimal> OccupiedSecondsAsync(RebuildWorld world, Guid slot, DateTimeOffset hour)
    {
        await using var command = world.DataSource.CreateCommand(
            "SELECT occupied_seconds FROM analytics.occupancy_hour WHERE slot_id = $1 AND period_start = $2");
        command.Parameters.AddWithValue(slot);
        command.Parameters.AddWithValue(hour.UtcDateTime);
        return (decimal)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static List<BsonDocument> Lines(string path)
    {
        using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(BsonDocument.Parse)];
    }
}
