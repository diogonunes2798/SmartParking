using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using Parking.Application.Lifecycle;
using Parking.Domain.Common;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// An <see cref="AggregationWorld"/> with the lifecycle on and a temporary archive directory, at
/// 2027-04-01 02:30 UTC: 90 days earlier is 2027-01-01 02:30, so the boundary is 02:00 that day. Its
/// MongoDB database has every index but the TTL one, so nothing is deleted behind a test's back; a
/// test deletes the expired documents itself to stand for the TTL monitor.
/// </summary>
internal sealed class LifecycleWorld : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset Boundary = new(2027, 1, 1, 2, 0, 0, TimeSpan.Zero);

    private readonly MongoFixture mongo;

    private LifecycleWorld(AggregationWorld world, MongoFixture mongo, string directory) =>
        (Aggregation, this.mongo, Directory) = (world, mongo, directory);

    public AggregationWorld Aggregation { get; }

    public string Directory { get; }

    public Guid ParkId { get; private set; }

    public Guid ZoneId { get; private set; }

    public List<Guid> Slots { get; private set; } = [];

    public LifecycleRunner Lifecycle => Aggregation.Services.GetRequiredService<LifecycleRunner>();

    public IMongoCollection<BsonDocument> Events =>
        mongo.Client.GetDatabase(Aggregation.MongoDatabase).GetCollection<BsonDocument>("occupancy_events");

    public static async Task<LifecycleWorld> CreateAsync(
        PostgresFixture postgres,
        MongoFixture mongo,
        RedisFixture redis,
        int slots = 1,
        bool enabled = true,
        Action<IServiceCollection>? configure = null)
    {
        var directory = System.IO.Directory.CreateTempSubdirectory("parking-archive-").FullName;
        var aggregation = await AggregationWorld.CreateAsync(
            postgres,
            mongo,
            redis,
            Now,
            settings: new()
            {
                ["Lifecycle:Enabled"] = enabled ? "true" : "false",
                ["Lifecycle:ArchiveDirectory"] = directory,
                ["Lifecycle:BatchSize"] = "3",
            },
            configure: configure);
        var world = new LifecycleWorld(aggregation, mongo, directory);
        // The indexes as in production, the selection hints one of them; without the TTL, see above.
        await aggregation.Services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(TestContext.Current.CancellationToken);
        await world.Events.Indexes.DropOneAsync("ttl_expire_at", TestContext.Current.CancellationToken);
        var (park, created) = await aggregation.SeedAsync([.. Enumerable.Repeat((VehicleType.Car, true), slots)]);
        (world.ParkId, world.ZoneId, world.Slots) = (park.Id, park.ZoneId, [.. created.Select(slot => slot.Id)]);
        return world;
    }

    public async Task<Guid> EventAsync(Guid slot, string type, DateTimeOffset occurredAt, Guid? id = null)
    {
        var eventId = id ?? Guid.CreateVersion7();
        await Aggregation.AppendAsync(ParkId, ZoneId, slot, type, occurredAt, eventId);
        return eventId;
    }

    /// <summary>Ten minutes later, so what was received is behind the watermark minus the overlap.</summary>
    public async Task AggregateAsync()
    {
        Aggregation.Clock.Advance(TimeSpan.FromMinutes(10));
        await Aggregation.Aggregator.RunAsync(TestContext.Current.CancellationToken);
    }

    public async Task<List<Guid>> ExpiringAsync()
    {
        var documents = await Events.Find(new BsonDocument("expireAt", new BsonDocument("$ne", BsonNull.Value)))
            .ToListAsync(TestContext.Current.CancellationToken);
        return [.. documents.Select(document => Uuid(document["_id"]))];
    }

    public async Task<BsonDocument> DocumentAsync(Guid id) =>
        await Events.Find(new BsonDocument("_id", new BsonBinaryData(id, GuidRepresentation.Standard)))
            .SingleAsync(TestContext.Current.CancellationToken);

    /// <summary>(id, state, file name, count, sha256) of every batch.</summary>
    public async Task<List<(Guid Id, string State, string File, int Count, string Sha256)>> BatchesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = Aggregation.Services.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("SELECT id, state, file_name, document_count, sha256 FROM analytics.archive_batches ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(ct);
        var batches = new List<(Guid, string, string, int, string)>();
        while (await reader.ReadAsync(ct))
        {
            batches.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4)));
        }

        return batches;
    }

    /// <summary>The archived documents of a file, read independently of the code under test.</summary>
    public List<BsonDocument> ReadFile(string file, out string sha256)
    {
        using var content = new MemoryStream();
        using (var stream = File.OpenRead(Path.Combine(Directory, file)))
        using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
        {
            gzip.CopyTo(content);
        }

        var bytes = content.ToArray();
        sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return [.. Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(BsonDocument.Parse)];
    }

    /// <summary>
    /// The invariant of the lifecycle: every document that will expire is, exactly as stored, in a
    /// verified or marked batch whose file still has its recorded count and hash.
    /// </summary>
    public async Task AssertExpiringOnlyIfArchivedAsync()
    {
        var archived = new Dictionary<Guid, BsonDocument>();
        foreach (var batch in (await BatchesAsync()).Where(batch => batch.State is "Verified" or "Marked"))
        {
            var documents = ReadFile(batch.File, out var sha256);
            Assert.Equal(batch.Count, documents.Count);
            Assert.Equal(batch.Sha256, sha256);
            foreach (var document in documents)
            {
                archived[Uuid(document["_id"])] = document;
            }
        }

        foreach (var id in await ExpiringAsync())
        {
            Assert.True(archived.TryGetValue(id, out var copy), $"Event {id} expires without being in a verified file.");
            var stored = await DocumentAsync(id);
            stored.Remove("expireAt");
            Assert.Equal(stored, copy);
        }
    }

    /// <summary>What the TTL monitor does to the marked documents.</summary>
    public Task ExpireNowAsync() =>
        Events.DeleteManyAsync(new BsonDocument("expireAt", new BsonDocument("$ne", BsonNull.Value)), TestContext.Current.CancellationToken);

    public async Task<DateTimeOffset?> ArchivedBeforeAsync()
    {
        await using var command = Aggregation.Services.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("SELECT archived_before FROM analytics.aggregation_state");
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        return await reader.ReadAsync(TestContext.Current.CancellationToken) && !reader.IsDBNull(0)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : null;
    }

    public async ValueTask DisposeAsync()
    {
        await Aggregation.DisposeAsync();
        System.IO.Directory.Delete(Directory, recursive: true);
    }

    private static Guid Uuid(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
