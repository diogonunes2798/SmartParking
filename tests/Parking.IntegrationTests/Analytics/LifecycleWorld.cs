using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Lifecycle;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// The lifecycle over a database of its own, with the simulated clock three months after the events
/// (spec section 9). "Expiring" is an event on its way out: marked for the TTL in H, deleted in V-PG.
/// </summary>
public abstract class LifecycleWorld : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2027, 4, 1, 2, 30, 0, TimeSpan.Zero);

    /// <summary>90 days before <see cref="Now"/>, ten minutes later (events are aggregated before running).</summary>
    public static readonly DateTimeOffset Boundary = new(2027, 1, 1, 2, 0, 0, TimeSpan.Zero);

    private protected LifecycleWorld()
    {
    }

    private protected AggregationWorld Aggregation { get; private set; } = null!;

    public string Directory { get; } = System.IO.Directory.CreateTempSubdirectory("parking-archive-").FullName;

    public Guid ParkId { get; private set; }

    public Guid ZoneId { get; private set; }

    public List<Guid> Slots { get; private set; } = [];

    /// <summary>The events appended through <see cref="EventAsync"/>.</summary>
    protected List<Guid> Appended { get; } = [];

    public IServiceProvider Services => Aggregation.Services;

    public LifecycleRunner Lifecycle => Services.GetRequiredService<LifecycleRunner>();

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    private protected async Task StartAsync(AggregationWorld aggregation, int slots)
    {
        Aggregation = aggregation;
        var (park, created) = await aggregation.SeedAsync([.. Enumerable.Repeat((VehicleType.Car, true), slots)]);
        (ParkId, ZoneId, Slots) = (park.Id, park.ZoneId, [.. created.Select(slot => slot.Id)]);
    }

    private protected Dictionary<string, string?> Settings(bool enabled) => new()
    {
        ["Lifecycle:Enabled"] = enabled ? "true" : "false",
        ["Lifecycle:ArchiveDirectory"] = Directory,
        ["Lifecycle:BatchSize"] = "3",
    };

    public async Task<Guid> EventAsync(Guid slot, string type, DateTimeOffset occurredAt, Guid? id = null)
    {
        var eventId = id ?? Guid.CreateVersion7();
        await Aggregation.AppendAsync(ParkId, ZoneId, slot, type, occurredAt, eventId);
        Appended.Add(eventId);
        return eventId;
    }

    /// <summary>Aggregates ten minutes after the events arrived, so the lifecycle sees them aggregated.</summary>
    public async Task AggregateAsync()
    {
        Aggregation.Clock.Advance(TimeSpan.FromMinutes(10));
        await Aggregation.Aggregator.RunAsync(Ct);
    }

    public void AdvanceClock(TimeSpan by) => Aggregation.Clock.Advance(by);

    public DateTimeOffset UtcNow => Aggregation.Clock.GetUtcNow();

    public Task<List<(DateTimeOffset Period, decimal Occupied, decimal Available, int Transitions)>> RowsAsync(string level, Guid slotId) =>
        Aggregation.RowsAsync(level, slotId);

    public Task ExecuteAsync(string sql, params object[] parameters) => Aggregation.ExecuteAsync(sql, parameters);

    /// <summary>What the projectors do before an event may be archived; V-PG has none to wait for.</summary>
    public abstract Task ProjectAllAsync();

    public abstract Task<List<Guid>> ExpiringAsync();

    /// <summary>Whether the event is stored and not on its way out.</summary>
    public abstract Task<bool> IsKeptAsync(Guid id);

    /// <summary>Removes the events on their way out, as the TTL monitor would.</summary>
    public abstract Task ExpireNowAsync();

    /// <summary>Gives the event an earlier instant of reception, as one that came in before the last aggregation.</summary>
    public abstract Task SetReceivedAtAsync(Guid id, DateTimeOffset receivedAt);

    /// <summary>The invariant of the archive: nothing is expiring without being in a verified file.</summary>
    public abstract Task AssertExpiringOnlyIfArchivedAsync();

    public async Task<List<(Guid Id, string State, string File, int Count, string Sha256)>> BatchesAsync()
    {
        await using var command = Services.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("SELECT id, state, file_name, document_count, sha256 FROM analytics.archive_batches ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var batches = new List<(Guid, string, string, int, string)>();
        while (await reader.ReadAsync(Ct))
        {
            batches.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4)));
        }

        return batches;
    }

    /// <summary>The lines of one archive file, and the hash of its uncompressed content.</summary>
    public string[] ReadLines(string file, out string sha256)
    {
        using var content = new MemoryStream();
        using (var stream = File.OpenRead(Path.Combine(Directory, file)))
        using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
        {
            gzip.CopyTo(content);
        }

        var bytes = content.ToArray();
        sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The lines of every verified or marked batch, each checked against its record.</summary>
    protected async Task<List<string>> VerifiedLinesAsync()
    {
        var lines = new List<string>();
        foreach (var batch in (await BatchesAsync()).Where(batch => batch.State is "Verified" or "Marked"))
        {
            var read = ReadLines(batch.File, out var sha256);
            Assert.Equal(batch.Count, read.Length);
            Assert.Equal(batch.Sha256, sha256);
            lines.AddRange(read);
        }

        return lines;
    }

    public async Task<DateTimeOffset?> ArchivedBeforeAsync()
    {
        await using var command = Services.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("SELECT archived_before FROM analytics.aggregation_state");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        return await reader.ReadAsync(Ct) && !reader.IsDBNull(0)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : null;
    }

    public async ValueTask DisposeAsync()
    {
        await Aggregation.DisposeAsync();
        System.IO.Directory.Delete(Directory, recursive: true);
        GC.SuppressFinalize(this);
    }
}
