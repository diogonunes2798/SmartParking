extern alias seeder;

using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;
using seeder::Parking.Seeder;

namespace Parking.IntegrationTests.Seeder;

/// <summary>
/// The same seed has to give the same content in H, V-PG and V-MG (guide F6, step 8): a load compares the variants
/// only if they start from the same data. Ids are new in every build, so the content is compared by counts, by the
/// event ids (they come from the generator, not from the catalogue) and by what the history is summarised into. V-PG
/// and V-MG also have to leave each slot in the state of its last event, because they have no rebuild to compute it
/// later, as H has with Redis.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SeederVariantParityTests(PostgresFixture postgres, MongoFixture mongo)
{
    private const int Seed = 20261203;
    private const int Days = 2;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3000);

    private static readonly CatalogueOptions Catalogue = new(Seed, Zones: 2, ParksPerZone: 2, SlotsPerPark: 3, Drivers: 7, OpenSessions: 5);

    private static readonly HistoryLoadOptions History = new(Catalogue, SeederWorld.WindowEnd, Days, Interval);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Seed_OfOneSeed_GivesTheSameContentInTheThreeVariants()
    {
        var content = new Dictionary<string, Content>();
        foreach (var variant in new[] { "H", "VPG", "VMG" })
        {
            await using var world = await SeederWorld.CreateAsync(postgres, mongo, variant: variant);
            Assert.True((await world.Services.GetRequiredService<CatalogueSeeder>().RunAsync(Catalogue, Ct)).IsSuccess, variant);
            var history = await world.Services.GetRequiredService<HistoryLoader>().RunAsync(History, Ct);
            Assert.True(history.IsSuccess, $"{variant}: {history.Error?.Code}");
            content[variant] = await ReadAsync(world);
            Assert.Equal(content[variant].EventIds.Count, history.Value.Events);
        }

        var reference = content["H"];
        Assert.NotEmpty(reference.EventIds);
        Assert.Equal(reference.Entities, content["VPG"].Entities);
        Assert.Equal(reference.Entities, content["VMG"].Entities);
        Assert.Equal(reference.EventIds, content["VPG"].EventIds);
        Assert.Equal(reference.EventIds, content["VMG"].EventIds);
        Assert.Equal(reference.Summaries, content["VPG"].Summaries);
        Assert.Equal(reference.Summaries, content["VMG"].Summaries);
    }

    [Theory]
    [InlineData("VPG")]
    [InlineData("VMG")]
    public async Task History_InAMonolithicVariant_LeavesEachSlotInTheStateOfItsLastEvent(string variant)
    {
        await using var world = await SeederWorld.CreateAsync(postgres, mongo, variant: variant);
        await world.Services.GetRequiredService<CatalogueSeeder>().RunAsync(Catalogue, Ct);
        await world.Services.GetRequiredService<HistoryLoader>().RunAsync(History, Ct);

        var (expected, actual) = variant == "VPG" ? await PostgresStatesAsync(world) : await MongoStatesAsync(world);

        Assert.Equal(12, expected.Count);
        Assert.Equal(expected, actual);
    }

    private static async Task<(Dictionary<Guid, string> Expected, Dictionary<Guid, string> Actual)> PostgresStatesAsync(SeederWorld world)
    {
        var expected = (await world.RowsAsync(
            "SELECT DISTINCT ON (slot_id) slot_id, type FROM ingest.occupancy_events ORDER BY slot_id, occurred_at DESC, event_id DESC"))
            .ToDictionary(row => (Guid)row[0], row => (string)row[1]);
        var actual = (await world.RowsAsync("SELECT slot_id, state FROM ingest.slot_state"))
            .ToDictionary(row => (Guid)row[0], row => (string)row[1]);
        return (expected, actual);
    }

    private static async Task<(Dictionary<Guid, string> Expected, Dictionary<Guid, string> Actual)> MongoStatesAsync(SeederWorld world)
    {
        var events = await world.Mongo.GetCollection<BsonDocument>("occupancy_events").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
        var expected = events
            .GroupBy(document => Uuid(document["slotId"]))
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(document => document["occurredAt"].ToUniversalTime())
                    .ThenByDescending(document => Uuid(document["_id"])).First()["type"].AsString);
        var states = await world.Mongo.GetCollection<BsonDocument>("slot_state").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
        return (expected, states.ToDictionary(document => Uuid(document["_id"]), document => document["state"].AsString));
    }

    private static async Task<Content> ReadAsync(SeederWorld world) =>
        world.Variant == "VMG" ? await ReadMongoAsync(world) : await ReadPostgresAsync(world);

    private static async Task<Content> ReadPostgresAsync(SeederWorld world)
    {
        var entities = new List<long>();
        foreach (var table in new[] { "parks", "slots", "sensors", "tariffs", "users", "vehicles", "payment_methods" })
        {
            entities.Add(await world.ScalarAsync<long>($"SELECT count(*) FROM core.{table}"));
        }

        entities.Add(await world.ScalarAsync<long>("SELECT count(*) FROM core.sessions WHERE status = 'Open'"));
        var ids = world.Variant == "H"
            ? (await world.Mongo.GetCollection<BsonDocument>("occupancy_events").Find(FilterDefinition<BsonDocument>.Empty)
                .Project(new BsonDocument("_id", 1)).ToListAsync(Ct)).Select(document => Uuid(document["_id"]))
            : (await world.RowsAsync("SELECT event_id FROM ingest.occupancy_events")).Select(row => (Guid)row[0]);
        var summaries = new List<string>();
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            var rows = await world.ScalarAsync<long>($"SELECT count(*) FROM analytics.occupancy_{level}");
            var occupied = await world.ScalarAsync<decimal>($"SELECT coalesce(sum(occupied_seconds), 0) FROM analytics.occupancy_{level}");
            var available = await world.ScalarAsync<decimal>($"SELECT coalesce(sum(available_seconds), 0) FROM analytics.occupancy_{level}");
            summaries.Add(string.Create(CultureInfo.InvariantCulture, $"{level}:{rows}:{occupied:0.###}:{available:0.###}"));
        }

        return new Content(entities, [.. ids.Order()], summaries);
    }

    private static async Task<Content> ReadMongoAsync(SeederWorld world)
    {
        var database = world.Mongo;
        var entities = new List<long>();
        foreach (var collection in new[] { "parks", "slots", "sensors", "tariffs", "users", "vehicles", "payment_methods" })
        {
            entities.Add(await database.GetCollection<BsonDocument>(collection).CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Ct));
        }

        entities.Add(await database.GetCollection<BsonDocument>("sessions").CountDocumentsAsync(new BsonDocument("status", "Open"), cancellationToken: Ct));
        var ids = (await database.GetCollection<BsonDocument>("occupancy_events").Find(FilterDefinition<BsonDocument>.Empty)
            .Project(new BsonDocument("_id", 1)).ToListAsync(Ct)).Select(document => Uuid(document["_id"]));
        var summaries = new List<string>();
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            var rows = await database.GetCollection<BsonDocument>($"occupancy_{level}").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
            var occupied = rows.Sum(row => Decimal128.ToDecimal(row["occupiedSeconds"].AsDecimal128));
            var available = rows.Sum(row => Decimal128.ToDecimal(row["availableSeconds"].AsDecimal128));
            summaries.Add(string.Create(CultureInfo.InvariantCulture, $"{level}:{rows.Count}:{occupied:0.###}:{available:0.###}"));
        }

        return new Content(entities, [.. ids.Order()], summaries);
    }

    private static Guid Uuid(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);

    /// <summary>What the three variants must have equal: the counts, the event ids and the summaries.</summary>
    private sealed record Content(List<long> Entities, List<Guid> EventIds, List<string> Summaries);
}
