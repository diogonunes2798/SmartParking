using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Analytics;
using Parking.Application.Ingestion;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>V-PG: the reads of the aggregation over ingest.occupancy_events, with the contract of variant H's.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresOccupancyHistoryTests(MonolithicDatabaseFixture database)
    : IClassFixture<MonolithicDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private readonly Guid slot = Guid.CreateVersion7();
    private readonly Guid other = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IOccupancyHistory History => database.Services.GetRequiredService<IOccupancyHistory>();

    public async ValueTask InitializeAsync() => await database.ExecuteAsync("TRUNCATE ingest.occupancy_events, ingest.slot_state", Ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task LatestBeforeAsync_TwoEventsOfOneMillisecond_ReturnsBothForTheCallerToOrder()
    {
        await AppendAsync(slot, "occupied", At, At);
        var first = await AppendAsync(slot, "free", At.AddMinutes(1), At);
        var second = await AppendAsync(slot, "occupied", At.AddMinutes(1), At);
        await AppendAsync(slot, "free", At.AddMinutes(2), At);

        var latest = await History.LatestBeforeAsync([slot, other], At.AddMinutes(2), Ct);

        Assert.Equal(new[] { first, second }.Order(), latest.Select(e => e.EventId).Order());
        Assert.All(latest, e => Assert.Equal((slot, At.AddMinutes(1)), (e.SlotId, e.OccurredAt)));
    }

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task BetweenAsync_Range_IncludesItsStartAndNotItsEnd()
    {
        await AppendAsync(slot, "occupied", At.AddMinutes(-1), At);
        var atStart = await AppendAsync(slot, "free", At, At);
        var inside = await AppendAsync(other, "occupied", At.AddMinutes(30), At);
        await AppendAsync(slot, "occupied", At.AddHours(1), At);

        var events = await History.BetweenAsync([slot, other], At, At.AddHours(1), Ct);

        Assert.Equal(new[] { atStart, inside }.Order(), events.Select(e => e.EventId).Order());
        Assert.True(events.Single(e => e.EventId == inside).Occupied);
    }

    [Fact]
    [Trait("Scenario", "D1")]
    public async Task ReceivedSinceAsync_LateEvents_GivesTheEarliestAndCountsThoseBeforeTheBoundary()
    {
        await AppendAsync(slot, "occupied", At.AddHours(-3), At.AddMinutes(-10));
        await AppendAsync(slot, "free", At.AddHours(-2), At.AddMinutes(5));
        await AppendAsync(slot, "occupied", At, At.AddMinutes(6));

        var received = Assert.Single(await History.ReceivedSinceAsync(At, At, At.AddHours(-1), Ct));

        Assert.Equal((slot, At.AddHours(-2), 1L), (received.SlotId, received.EarliestOccurredAt, received.BeforeBoundary));
        Assert.Equal(0, Assert.Single(await History.ReceivedSinceAsync(At, At, null, Ct)).BeforeBoundary);
    }

    private async Task<Guid> AppendAsync(Guid slotId, string type, DateTimeOffset occurredAt, DateTimeOffset receivedAt)
    {
        var id = Guid.CreateVersion7();
        await database.Services.GetRequiredService<IOccupancyEventStore>().AppendAsync(
            new OccupancyEvent(id, Guid.CreateVersion7(), slotId, Guid.CreateVersion7(), Guid.CreateVersion7(), type, occurredAt, receivedAt, null, null), Ct);
        return id;
    }
}
