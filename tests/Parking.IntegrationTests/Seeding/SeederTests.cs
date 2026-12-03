extern alias seeder;

using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using seeder::Parking.Seeder;

namespace Parking.IntegrationTests.Seeding;

/// <summary>The seeding tool of the snapshots (guião F5, step 7), on its own databases with a small catalogue.</summary>
[Trait("Category", "Integration")]
public sealed class SeederTests(PostgresFixture postgres, MongoFixture mongo) : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("parking-seeder-");
    private readonly string name = $"seed_{Guid.CreateVersion7():N}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Catalogue_OnAnEmptyDatabase_CreatesParksDriversAndOpenSessions()
    {
        var configuration = await ConfigurationAsync();

        var first = await RunAsync(configuration, Catalogue(FileIn("catalogue.json")));
        var second = await RunAsync(configuration, Catalogue(FileIn("again.json")));

        Assert.True(first.Exit == 0, first.Error);
        Assert.NotEqual(0, second.Exit);
        Assert.False(File.Exists(FileIn("again.json")));
        await using var data = NpgsqlDataSource.Create(postgres.OwnerConnectionStringFor(name));
        await using var command = data.CreateCommand(
            """
            SELECT (SELECT count(*) FROM core.parks), (SELECT count(*) FROM core.slots), (SELECT count(*) FROM core.sensors),
                   (SELECT count(*) FROM core.tariffs), (SELECT count(*) FROM core.users), (SELECT count(*) FROM core.vehicles),
                   (SELECT count(*) FROM core.payment_methods), (SELECT count(*) FROM core.sessions WHERE status = 'Open')
            """);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        Assert.Equal([2L, 6L, 6L, 2L, 4L, 4L, 4L, 2L], Enumerable.Range(0, 8).Select(reader.GetInt64));
        using var manifest = await ReadJsonAsync("catalogue.json");
        Assert.Equal(6, manifest.RootElement.GetProperty("slots").GetArrayLength());
        Assert.Equal(4, manifest.RootElement.GetProperty("drivers").GetArrayLength());
        Assert.Equal(2, manifest.RootElement.GetProperty("openSessions").GetArrayLength());
    }

    [Fact]
    public async Task History_AfterTheCatalogue_LoadsTheWindowAsProjectedEventsAndRefusesAfterAggregation()
    {
        var configuration = await ConfigurationAsync();
        Assert.Equal(0, (await RunAsync(configuration, Catalogue(FileIn("catalogue.json")))).Exit);
        const string End = "2026-12-01T15:30:00Z";

        var loaded = await RunAsync(configuration, History("history.json", End));

        Assert.True(loaded.Exit == 0, loaded.Error);
        using var manifest = await ReadJsonAsync("history.json");
        var events = await mongo.Client.GetDatabase(name).GetCollection<BsonDocument>("occupancy_events").Find(new BsonDocument()).ToListAsync(Ct);
        // 6 slots reporting every hour over 24 hours; the jitter may move one report out per slot.
        Assert.InRange(events.Count, 6 * 23, 6 * 25);
        Assert.Equal(events.Count, manifest.RootElement.GetProperty("events").GetInt32());
        var end = new DateTime(2026, 12, 1, 15, 30, 0, DateTimeKind.Utc);
        Assert.All(events, e =>
        {
            Assert.False(e.Contains("pending"));
            Assert.Equal(e["occurredAt"], e["receivedAt"]);
            Assert.InRange(e["occurredAt"].ToUniversalTime(), end.AddDays(-1), end.AddMilliseconds(-1));
        });

        // The manifest states which slots end occupied, to check the rebuilt state against.
        using var catalogue = await ReadJsonAsync("catalogue.json");
        var slotIds = catalogue.RootElement.GetProperty("slots").EnumerateArray()
            .Select(slot => slot.GetProperty("slotId").GetGuid()).ToList();
        var occupied = events.GroupBy(e => e["slotId"].AsGuid)
            .Where(slot => slot.MaxBy(e => e["occurredAt"].ToUniversalTime())!["type"].AsString == "occupied")
            .Select(slot => slotIds.IndexOf(slot.Key)).Order();
        Assert.Equal(occupied, manifest.RootElement.GetProperty("occupiedAtEnd").EnumerateArray().Select(e => e.GetInt32()));

        // The same seed and window give the same stream on another database, whatever the ids.
        var other = new ConfigurationBuilder().AddConfiguration(configuration)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Mongo:Database"] = $"{name}_b" }).Build();
        Assert.Equal(0, (await RunAsync(other, History("history-b.json", End))).Exit);
        using var repeated = await ReadJsonAsync("history-b.json");
        Assert.Equal(
            manifest.RootElement.GetProperty("sha256").GetString(), repeated.RootElement.GetProperty("sha256").GetString());

        // Once aggregated, older receivedAt values are never read again: loading is refused.
        await using var data = NpgsqlDataSource.Create(postgres.OwnerConnectionStringFor(name));
        await using var command = data.CreateCommand(
            "INSERT INTO analytics.aggregation_state (id, aggregated_from, aggregated_until, received_watermark) VALUES (1, now(), now(), now())");
        await command.ExecuteNonQueryAsync(Ct);
        var late = await RunAsync(other, History("late.json", "2026-11-01T00:00:00Z"));
        Assert.NotEqual(0, late.Exit);
        Assert.Contains("aggregat", late.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task History_WhenAggregationRunsDuringTheLoad_IsRefused()
    {
        var configuration = await ConfigurationAsync();
        Assert.Equal(0, (await RunAsync(configuration, Catalogue(FileIn("catalogue.json")))).Exit);
        var catalogue = JsonSerializer.Deserialize<CatalogueManifest>(
            await File.ReadAllTextAsync(FileIn("catalogue.json"), Ct), JsonSerializerOptions.Web)!;
        await using var provider = SeederComposition.Build(configuration);
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await using var data = NpgsqlDataSource.Create(postgres.OwnerConnectionStringFor(name));
        var loader = new HistoryLoader(
            services.GetRequiredService<ITopologySource>(),
            services.GetRequiredService<IOccupancySummaryStore>(),
            new ImportWithAConcurrentAggregation(services.GetRequiredService<IOccupancyHistoryImport>(), data),
            TimeProvider.System);

        var refusal = await Assert.ThrowsAsync<SeedingRefusedException>(() => loader.LoadAsync(
            catalogue, new HistoryOptions(7, 1, TimeSpan.FromHours(1), new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)), _ => { }, Ct));

        Assert.Contains("while", refusal.Message, StringComparison.Ordinal);
    }

    public void Dispose() => directory.Delete(recursive: true);

    private static string[] Catalogue(string output) =>
        ["catalogue", "--seed", "7", "--zones", "2", "--parks-per-zone", "1", "--slots-per-park", "3",
            "--drivers", "4", "--open-sessions", "2", "--out", output];

    private string[] History(string output, string end) =>
        ["history", "--seed", "7", "--catalogue", FileIn("catalogue.json"), "--days", "1", "--report-seconds", "3600",
            "--end", end, "--out", FileIn(output)];

    private string FileIn(string file) => Path.Combine(directory.FullName, file);

    private async Task<JsonDocument> ReadJsonAsync(string file) => JsonDocument.Parse(await File.ReadAllTextAsync(FileIn(file), Ct));

    private async Task<IConfigurationRoot> ConfigurationAsync()
    {
        var settings = new Dictionary<string, string?>(PersonalDataTestKeys.Settings)
        {
            ["Persistence:Variant"] = "H",
            ["ConnectionStrings:Postgres"] = await postgres.CreateMigratedDatabaseAsync(name, Ct),
            ["ConnectionStrings:Mongo"] = mongo.ConnectionString,
            ["Mongo:Database"] = name,
        };
        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    private static async Task<(int Exit, string Error)> RunAsync(IConfiguration configuration, string[] arguments)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await SeederCommand.Create(configuration).Parse(arguments)
            .InvokeAsync(new() { Output = output, Error = error }, Ct);
        return (exit, error.ToString());
    }

    private static async Task MarkAggregatedAsync(NpgsqlDataSource data, CancellationToken cancellationToken)
    {
        await using var command = data.CreateCommand(
            "INSERT INTO analytics.aggregation_state (id, aggregated_from, aggregated_until, received_watermark) VALUES (1, now(), now(), now()) ON CONFLICT (id) DO NOTHING");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The real import, with the aggregation of a worker finishing while it runs.</summary>
    private sealed class ImportWithAConcurrentAggregation(IOccupancyHistoryImport import, NpgsqlDataSource data)
        : IOccupancyHistoryImport
    {
        public async Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken)
        {
            await import.ImportAsync(events, cancellationToken);
            await MarkAggregatedAsync(data, cancellationToken);
        }
    }
}
