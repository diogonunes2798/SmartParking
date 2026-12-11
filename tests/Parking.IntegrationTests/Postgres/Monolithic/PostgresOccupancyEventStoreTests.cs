extern alias simulator;

using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Ingestion;
using Parking.Infrastructure.Postgres;
using Parking.Infrastructure.Redis.Occupancy;
using Parking.IntegrationTests.Fixtures;
using simulator::Parking.Simulator.Generation;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// V-PG (F6): the event and the state of its slot are written together, with the ordering rules of the
/// Lua script of variant H: the state advances only with a newer <c>occurredAt</c>, ties go to the
/// larger <c>eventId</c>, and an <c>eventId</c> already accepted changes nothing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresOccupancyEventStoreTests(MonolithicDatabaseFixture database, RedisFixture redis)
    : IClassFixture<MonolithicDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServiceProvider Services => database.Services;

    private NpgsqlDataSource Owner => database.Owner;

    private IOccupancyEventStore Store => Services.GetRequiredService<IOccupancyEventStore>();

    public async ValueTask InitializeAsync() =>
        await database.ExecuteAsync("TRUNCATE ingest.occupancy_events, ingest.slot_state, ingest.rejected_events", Ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    [Trait("Scenario", "A1")]
    public async Task AppendAsync_NewEvent_StoresItAndTheStateOfItsSlot()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At, metadata: """{"temperatureC":18.2}""");

        var outcome = await Store.AppendAsync(stored, Ct);

        Assert.Equal(AppendOutcome.Accepted, outcome);
        Assert.Equal(("occupied", At, stored.EventId), await StateAsync(stored.SlotId));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM ingest.occupancy_events WHERE metadata->>'temperatureC' = '18.2'"));
    }

    [Fact]
    [Trait("Scenario", "A2")]
    public async Task AppendAsync_SameEventIdAgain_IsADuplicateAndChangesNothing()
    {
        var first = Event(Guid.CreateVersion7(), "occupied", At);
        await Store.AppendAsync(first, Ct);

        var outcome = await Store.AppendAsync(first with { Type = "free", OccurredAt = At.AddMinutes(1) }, Ct);

        Assert.Equal(AppendOutcome.Duplicate, outcome);
        Assert.Equal(("occupied", At, first.EventId), await StateAsync(first.SlotId));
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM ingest.occupancy_events"));
    }

    [Fact]
    [Trait("Scenario", "A3")]
    public async Task AppendAsync_OlderEventArrivingLater_IsStoredAndLeavesTheState()
    {
        var newer = Event(Guid.CreateVersion7(), "occupied", At.AddSeconds(10));
        await Store.AppendAsync(newer, Ct);

        var outcome = await Store.AppendAsync(Event(Guid.CreateVersion7(), "free", At, newer.SlotId), Ct);

        Assert.Equal(AppendOutcome.Accepted, outcome);
        Assert.Equal(("occupied", At.AddSeconds(10), newer.EventId), await StateAsync(newer.SlotId));
        Assert.Equal(2, await CountAsync("SELECT count(*) FROM ingest.occupancy_events"));
    }

    // The ids differ where signed, little-endian or text comparisons would disagree.
    [Theory]
    [Trait("Scenario", "A3")]
    [InlineData("7fffffff-0000-7000-8000-000000000000", "80000000-0000-7000-8000-000000000000")]
    [InlineData("0193a1f0-0000-7000-8000-000000000001", "0193a1f0-0000-7000-8000-000000000002")]
    [InlineData("0193a1f0-00ff-7000-8000-000000000000", "0193a1f0-0100-7000-8000-000000000000")]
    [InlineData("0193a1f0-0000-7000-7fff-000000000000", "0193a1f0-0000-7000-8000-000000000000")]
    public async Task AppendAsync_TieOnTheInstant_TheLargerEventIdWinsAsInTheLuaScript(string smallerText, string largerText)
    {
        var smaller = Guid.Parse(smallerText);
        var larger = Guid.Parse(largerText);

        foreach (var largerFirst in new[] { true, false })
        {
            var slot = Guid.CreateVersion7();
            var events = new[] { Event(smaller, "occupied", At, slot), Event(larger, "free", At, slot) };
            if (largerFirst)
            {
                Array.Reverse(events);
            }

            foreach (var delivered in events)
            {
                await Store.AppendAsync(delivered, Ct);
                await OccupancyScript.ApplyEventAsync(
                    redis.Connection.GetDatabase(),
                    new OccupancyChange(slot, delivered.EventId, delivered.Type, At.ToUnixTimeMilliseconds()),
                    Ct);
            }

            Assert.Equal("free", (await StateAsync(slot)).State);
            Assert.Equal("free", (await Redis.RedisState.SlotAsync(redis.Connection.GetDatabase(), slot))["state"]);
            // The two orders reuse the ids, which are unique in the table.
            await ExecuteAsync("DELETE FROM ingest.occupancy_events");
        }

    }

    [Fact]
    [Trait("Scenario", "A3")]
    public async Task AppendAsync_SimulatedEventsWithDuplicates_FinalStateMatchesEventOrder()
    {
        var slots = Enumerable.Range(0, 5).Select(_ => new SimulatedSlot(Guid.CreateVersion7(), Guid.CreateVersion7())).ToList();
        var options = new SimulationOptions(77, At, 30, TimeSpan.FromMinutes(30), 0.3, 0.3, TimeSpan.FromMinutes(60), 0.2);
        var deliveries = OccupancySimulation.Generate(slots, options).Deliveries;

        foreach (var delivered in deliveries)
        {
            await Store.AppendAsync(
                Event(delivered.EventId, delivered.Type, delivered.OccurredAt, delivered.SlotId), Ct);
        }

        foreach (var slot in slots)
        {
            var expected = deliveries.Where(e => e.SlotId == slot.SlotId).DistinctBy(e => e.EventId)
                .Aggregate((best, next) => EventOrder.Compare(next, best) > 0 ? next : best);
            var state = await StateAsync(slot.SlotId);
            Assert.Equal((expected.Type, expected.EventId), (state.State, state.EventId));
        }

        Assert.Equal(deliveries.Select(e => e.EventId).Distinct().Count(), await CountAsync("SELECT count(*) FROM ingest.occupancy_events"));
    }

    /// <summary>The rules hold when the writes of one slot overlap: H's are atomic in Lua, V-PG's rest on the row lock of the upsert.</summary>
    [Fact]
    [Trait("Scenario", "A3")]
    public async Task AppendAsync_ConcurrentEventsOfOneSlot_EndsAtTheLatestAndCountsEachOnce()
    {
        var slot = Guid.CreateVersion7();
        var random = new Random(20261211);
        var events = Enumerable.Range(0, 48)
            .Select(i => Event(Guid.CreateVersion7(), i % 2 == 0 ? "occupied" : "free", At.AddSeconds(i), slot))
            .ToList();
        // A tie on the latest instant, and every fourth event sent twice.
        events.Add(Event(Guid.CreateVersion7(), "occupied", At.AddSeconds(47), slot));
        var deliveries = events.Concat(events.Where((_, i) => i % 4 == 0)).OrderBy(_ => random.Next()).ToList();

        var outcomes = await Task.WhenAll(deliveries.Select(delivered => Store.AppendAsync(delivered, Ct)));

        var expected = events.OrderBy(e => e.OccurredAt).ThenBy(e => e.EventId.ToString(), StringComparer.Ordinal).Last();
        Assert.Equal((expected.Type, expected.OccurredAt, expected.EventId), await StateAsync(slot));
        Assert.Equal(events.Count, outcomes.Count(outcome => outcome == AppendOutcome.Accepted));
        Assert.Equal(deliveries.Count - events.Count, outcomes.Count(outcome => outcome == AppendOutcome.Duplicate));
        Assert.Equal(events.Count, await CountAsync("SELECT count(*) FROM ingest.occupancy_events"));
    }

    [Fact]
    public async Task AppendAsync_MoreThanMillisecondPrecision_IsStoredToTheMillisecond()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At.AddTicks(12_345));

        await Store.AppendAsync(stored, Ct);

        // As the BSON date of variant H and the milliseconds of its script.
        Assert.Equal(At.AddMilliseconds(1), (await StateAsync(stored.SlotId)).OccurredAt);
    }

    [Fact]
    public async Task AppendAsync_StoreNotReachable_IsUnavailableAndNeverAccepted()
    {
        await using var unreachable = new ServiceCollection()
            .AddLogging()
            .AddPostgresInfrastructure("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1", "ready", TimeSpan.FromSeconds(1))
            .AddPostgresMonolithicIngestion()
            .BuildServiceProvider();

        var outcome = await unreachable.GetRequiredService<IOccupancyEventStore>().AppendAsync(Event(Guid.CreateVersion7(), "free", At), Ct);

        Assert.Equal(AppendOutcome.Unavailable, outcome);
    }

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task TryRecordAsync_RejectedBodyWithANulCharacter_IsKeptAsReceived()
    {
        var rejected = new RejectedEvent(
            Guid.CreateVersion7(), At, "validation-failed",
            new Dictionary<string, string[]> { ["body"] = ["not JSON"] }, "{\"a\":\0", 6, false);

        var recorded = await Services.GetRequiredService<IRejectedEventStore>().TryRecordAsync(rejected, Ct);

        Assert.True(recorded);
        Assert.Equal(1, await CountAsync("SELECT count(*) FROM ingest.rejected_events WHERE body = '\\x7b2261223a00'::bytea AND expire_at > now() + interval '29 days'"));
    }

    /// <summary>Variant H stores it, so V-PG must: a sender told "unavailable" would retry for ever (decision 47a).</summary>
    [Fact]
    [Trait("Scenario", "A1")]
    public async Task AppendAsync_MetadataWithAnEscapedNul_IsAccepted()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At, metadata: """{"label":"a\u0000b"}""");

        var outcome = await Store.AppendAsync(stored, Ct);

        Assert.Equal(AppendOutcome.Accepted, outcome);
    }

    [Fact]
    public async Task ApplicationRole_StoredEvent_CannotBeChanged()
    {
        await using var app = Services.GetRequiredService<NpgsqlDataSource>().CreateCommand("UPDATE ingest.occupancy_events SET type = 'free'");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => app.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    private static OccupancyEvent Event(Guid eventId, string type, DateTimeOffset occurredAt, Guid? slotId = null, string? metadata = null) =>
        new(eventId, Guid.CreateVersion7(), slotId ?? Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), type, occurredAt, At, "magnetic-v1", metadata);

    private async Task<(string State, DateTimeOffset OccurredAt, Guid EventId)> StateAsync(Guid slotId)
    {
        await using var command = Owner.CreateCommand("SELECT state, occurred_at, event_id FROM ingest.slot_state WHERE slot_id = $1");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), "The slot has no state.");
        return (reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetGuid(2));
    }

    private async Task<long> CountAsync(string sql)
    {
        await using var command = Owner.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = Owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
