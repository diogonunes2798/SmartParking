using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Ingestion;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// V-PG: the bulk load of a history (F5-H-IMP). There is no rebuild in this variant, so the state of each
/// slot is written with its events, by the same ordering rules as an event received.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresOccupancyEventImportTests(MonolithicDatabaseFixture database)
    : IClassFixture<MonolithicDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IOccupancyEventImport Import => database.Services.GetRequiredService<IOccupancyEventImport>();

    public async ValueTask InitializeAsync() => await database.ExecuteAsync("TRUNCATE ingest.occupancy_events, ingest.slot_state", Ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task ImportAsync_BatchesOutOfOrder_StoresThemAllAndLeavesTheLatestState()
    {
        var slot = Guid.CreateVersion7();
        var latest = Event(slot, "occupied", At.AddMinutes(5));
        Assert.True(await Import.IsEmptyAsync(Ct));

        await Import.ImportAsync([Event(slot, "free", At), latest, Event(slot, "free", At.AddMinutes(1))], Ct);
        await Import.ImportAsync([Event(slot, "free", At.AddMinutes(2))], Ct);

        Assert.False(await Import.IsEmptyAsync(Ct));
        Assert.Equal(4L, await ScalarAsync("SELECT count(*) FROM ingest.occupancy_events"));
        Assert.Equal(1L, await ScalarAsync($"SELECT count(*) FROM ingest.slot_state WHERE slot_id = '{slot}' AND state = 'occupied' AND event_id = '{latest.EventId}'"));
    }

    [Fact]
    public async Task ImportAsync_EventAlreadyStored_ThrowsAndKeepsNothingOfTheBatch()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At);
        await Import.ImportAsync([stored], Ct);

        await Assert.ThrowsAsync<PostgresException>(() => Import.ImportAsync([Event(Guid.CreateVersion7(), "free", At), stored], Ct));

        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM ingest.occupancy_events"));
        Assert.Equal(1L, await ScalarAsync("SELECT count(*) FROM ingest.slot_state"));
    }

    private static OccupancyEvent Event(Guid slot, string type, DateTimeOffset occurredAt) =>
        new(Guid.CreateVersion7(), Guid.CreateVersion7(), slot, Guid.CreateVersion7(), Guid.CreateVersion7(), type, occurredAt, occurredAt, "magnetic-v1", null);

    private async Task<long> ScalarAsync(string sql)
    {
        await using var command = database.Owner.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
