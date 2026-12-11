using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Parking.Application.Analytics;
using Parking.Application.Diagnostics;
using Parking.Application.Ingestion;
using Parking.Application.Lifecycle;
using Parking.Infrastructure.Postgres;
using Parking.Infrastructure.Postgres.Ingestion;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// V-PG (decision 45a): the lifecycle of the application layer over PostgreSQL. Events are exported,
/// the file read back and only then deleted; what H keeps back is kept back (F4-D2), and rejected events
/// go after 30 days on the real clock whether or not the lifecycle is on.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresLifecycleTests(MonolithicDatabaseFixture database)
    : IClassFixture<MonolithicDatabaseFixture>, IAsyncLifetime
{
    // As the lifecycle tests of H: 90 days before it is 2027-01-01 02:30, so the boundary is 02:00 that day.
    private static readonly DateTimeOffset Now = new(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);

    private readonly Guid park = Guid.CreateVersion7();
    private readonly Guid zone = Guid.CreateVersion7();
    private readonly Guid slot = Guid.CreateVersion7();
    private readonly FakeTimeProvider clock = new(Now);

    private ServiceProvider services = null!;
    private string directory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(
            """
            TRUNCATE ingest.occupancy_events, ingest.slot_state, ingest.rejected_events, core.parks,
                analytics.aggregation_state, analytics.archive_batches CASCADE
            """, Ct);
        directory = Directory.CreateTempSubdirectory("parking-archive-").FullName;
        await database.ExecuteAsync(
            $"""
            INSERT INTO core.parks (id, name, capacity, type, operator_id, zone_id, version, latitude, longitude)
            VALUES ('{park}', 'P', 10, 'Garage', gen_random_uuid(), '{zone}', 1, 38.7, -9.1);
            INSERT INTO core.slots (id, park_id, code, vehicle_type, is_active, version) VALUES ('{slot}', '{park}', 'A1', 'Car', true, 1);
            """, Ct);
        services = new ServiceCollection()
            .AddLogging()
            .AddMetrics()
            .AddSingleton<TimeProvider>(clock)
            .AddPostgresInfrastructure(database.ConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddPostgresMonolithicIngestion()
            .AddPostgresMonolithicArchive()
            .AddSingleton(new AggregationSettings())
            .AddSingleton(new LifecycleSettings { Enabled = true, ArchiveDirectory = directory, BatchSize = 3 })
            .AddSingleton<AnalyticsMetrics>()
            .AddSingleton<OccupancyAggregator>()
            .AddSingleton<LifecycleRunner>()
            .BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task Run_OldAggregatedEvents_ArchivesThenDeletesThemAndKeepsTheAnchorAndTheRecent()
    {
        Guid[] eligible =
        [
            await EventAsync("occupied", Old(20)), await EventAsync("free", Old(21)),
            await EventAsync("occupied", Old(25)), await EventAsync("free", Old(26)),
        ];
        var anchor = await EventAsync("occupied", Old(28));
        var recent = await EventAsync("free", new DateTimeOffset(2027, 3, 1, 12, 0, 0, TimeSpan.Zero));
        await AggregateAsync();

        var result = await services.GetRequiredService<LifecycleRunner>().RunAsync(Ct);

        Assert.Equal((4L, false), (result.Archived, result.VerificationFailed));
        Assert.Equal(new[] { anchor, recent }.Order(), (await StoredAsync()).Order());
        var archive = services.GetRequiredService<IEventArchive>();
        var archived = new List<Guid>();
        foreach (var file in Directory.GetFiles(directory, "*.ndjson.gz"))
        {
            archived.AddRange((await archive.ReadAsync(Path.GetFileName(file), Ct))!.EventIds);
        }

        Assert.Equal(eligible.Order(), archived.Order());
        // Events of the state of the slot are gone; the state itself stays.
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM ingest.slot_state"));
        Assert.Equal(0, (await services.GetRequiredService<LifecycleRunner>().RunAsync(Ct)).Archived);
    }

    [Fact]
    public async Task Run_EventReceivedAfterTheAggregation_IsKept()
    {
        await EventAsync("occupied", Old(28));
        await AggregateAsync();
        var unaggregated = await EventAsync("free", Old(22));

        await services.GetRequiredService<LifecycleRunner>().RunAsync(Ct);

        Assert.Contains(unaggregated, await StoredAsync());
    }

    [Fact]
    public async Task WriteAsync_ThenReadAsync_GivesBackTheSameContentAndAnAlteredFileGivesNone()
    {
        // As a sender may write it: over several lines, which an archive of one line per event cannot keep.
        await EventAsync("occupied", Old(20), "{\n  \"temperatureC\": 18.2\n}");
        await EventAsync("free", Old(28));
        await AggregateAsync();
        var archive = services.GetRequiredService<IEventArchive>();
        await using var batches = services.GetRequiredService<IArchivableEvents>()
            .SelectAsync([slot], Now, Now.AddYears(1), 10, Ct).GetAsyncEnumerator(Ct);
        Assert.True(await batches.MoveNextAsync());

        var written = await archive.WriteAsync(batches.Current, Ct);
        var read = await archive.ReadAsync(written.FileName, Ct);

        Assert.Equal((1, written.Sha256), (read!.Count, read.Sha256));
        Assert.Contains("\"temperatureC\":18.2", batches.Current[0].Document, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', batches.Current[0].Document);
        var path = Path.Combine(directory, written.FileName);
        var bytes = await File.ReadAllBytesAsync(path, Ct);
        await File.WriteAllBytesAsync(path, bytes[..(bytes.Length / 2)], Ct);
        var damaged = await archive.ReadAsync(written.FileName, Ct);
        // What the lifecycle compares before deleting anything: no content, or not the content written.
        Assert.True(damaged is null || damaged.Sha256 != written.Sha256);
        Assert.Null(await archive.ReadAsync("missing.ndjson.gz", Ct));
    }

    [Fact]
    public async Task PurgeAsync_ExpiredAndFreshRejections_DeletesOnlyTheExpired()
    {
        var rejections = services.GetRequiredService<IRejectedEventStore>();
        var expired = Guid.CreateVersion7();
        foreach (var id in new[] { expired, Guid.CreateVersion7() })
        {
            await rejections.TryRecordAsync(new RejectedEvent(id, Now, "validation-failed", new Dictionary<string, string[]>(), "{}", 2, false), Ct);
        }

        await database.ExecuteAsync($"UPDATE ingest.rejected_events SET expire_at = now() - interval '1 minute' WHERE id = '{expired}'", Ct);

        var deleted = await new RejectedEventPurge(services.GetRequiredService<Npgsql.NpgsqlDataSource>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<RejectedEventPurge>.Instance)
            .PurgeAsync(Ct);

        Assert.Equal(1, deleted);
        Assert.Equal(0L, await ScalarAsync($"SELECT count(*) FROM ingest.rejected_events WHERE id = '{expired}'"));
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM ingest.rejected_events"));
    }

    private static DateTimeOffset Old(int day) => new(2026, 12, day, 12, 0, 0, TimeSpan.Zero);

    private async Task<Guid> EventAsync(string type, DateTimeOffset occurredAt, string? metadata = null)
    {
        var id = Guid.CreateVersion7();
        await services.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            new OccupancyEvent(id, Guid.CreateVersion7(), slot, park, zone, type, occurredAt, clock.GetUtcNow(), "magnetic-v1", metadata), Ct);
        return id;
    }

    /// <summary>Ten minutes later, so what was received is behind the watermark minus the overlap.</summary>
    private async Task AggregateAsync()
    {
        clock.Advance(TimeSpan.FromMinutes(10));
        await services.GetRequiredService<OccupancyAggregator>().RunAsync(Ct);
    }

    private async Task<List<Guid>> StoredAsync()
    {
        await using var command = database.Owner.CreateCommand("SELECT event_id FROM ingest.occupancy_events");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using var command = database.Owner.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
