extern alias simulator;

using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Ingestion;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Fixtures;
using simulator::Parking.Simulator.Generation;

namespace Parking.IntegrationTests.Mongo.Monolithic;

/// <summary>
/// V-MG: the event and the state of its slot are written in one transaction, with the ordering rules of the Lua
/// script of variant H: the state advances only with a newer <c>occurredAt</c>, ties go to the larger
/// <c>eventId</c>, and an <c>eventId</c> already accepted changes nothing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MonolithicEventStoreTests(MongoFixture mongo) : IClassFixture<MongoFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private VmgDatabase database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IOccupancyEventStore Store => database.Services.GetRequiredService<IOccupancyEventStore>();

    public ValueTask InitializeAsync()
    {
        database = new VmgDatabase(mongo);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => database.DisposeAsync();

    [Fact]
    [Trait("Scenario", "A1")]
    public async Task AppendAsync_NewEvent_StoresItAndTheStateOfItsSlot()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At, metadata: """{"temperatureC":18.2}""");

        var outcome = await Store.AppendAsync(stored, Ct);

        Assert.Equal(AppendOutcome.Accepted, outcome);
        Assert.Equal(("occupied", At, stored.EventId), await StateAsync(stored.SlotId));
        var document = await database.Collection("occupancy_events").Find(new BsonDocument("_id", Uuid(stored.EventId))).SingleAsync(Ct);
        Assert.Equal(18.2, document["metadata"]["temperatureC"].ToDouble());
        // No pending state: nothing publishes this event.
        Assert.False(document.Contains("pending"));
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
        Assert.Equal(1, await CountEventsAsync());
    }

    [Fact]
    [Trait("Scenario", "A3")]
    public async Task AppendAsync_OlderEventArrivingLater_IsStoredAndLeavesTheState()
    {
        var slot = Guid.CreateVersion7();
        var latest = Event(Guid.CreateVersion7(), "occupied", At.AddMinutes(5), slot);

        await Store.AppendAsync(latest, Ct);
        var outcome = await Store.AppendAsync(Event(Guid.CreateVersion7(), "free", At, slot), Ct);

        Assert.Equal(AppendOutcome.Accepted, outcome);
        Assert.Equal(("occupied", At.AddMinutes(5), latest.EventId), await StateAsync(slot));
        Assert.Equal(2, await CountEventsAsync());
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
        var (smaller, larger) = (Guid.Parse(smallerText), Guid.Parse(largerText));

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
            }

            Assert.Equal("free", (await StateAsync(slot)).State);
            // The two orders reuse the ids, which are unique in the collection.
            await database.Collection("occupancy_events").DeleteManyAsync(FilterDefinition<BsonDocument>.Empty, Ct);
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
            await Store.AppendAsync(Event(delivered.EventId, delivered.Type, delivered.OccurredAt, delivered.SlotId), Ct);
        }

        foreach (var slot in slots)
        {
            var expected = deliveries.Where(e => e.SlotId == slot.SlotId).DistinctBy(e => e.EventId)
                .Aggregate((best, next) => EventOrder.Compare(next, best) > 0 ? next : best);
            var state = await StateAsync(slot.SlotId);
            Assert.Equal((expected.Type, expected.EventId), (state.State, state.EventId));
        }

        Assert.Equal(deliveries.Select(e => e.EventId).Distinct().Count(), await CountEventsAsync());
    }

    /// <summary>
    /// The rules hold when the writes of one slot overlap. H's are atomic in Lua and V-PG's wait on a row lock;
    /// here the second transaction fails at once with a write conflict and is retried.
    /// </summary>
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
        Assert.Equal(events.Count, await CountEventsAsync());
    }

    [Fact]
    public async Task AppendAsync_MoreThanMillisecondPrecision_IsStoredToTheMillisecond()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At.AddTicks(12_345));

        await Store.AppendAsync(stored, Ct);

        Assert.Equal(At.AddMilliseconds(1), (await StateAsync(stored.SlotId)).OccurredAt);
    }

    [Fact]
    public async Task AppendAsync_MetadataWithAnEscapedNul_IsAccepted()
    {
        var stored = Event(Guid.CreateVersion7(), "occupied", At, metadata: """{"label":"a\u0000b"}""");

        var outcome = await Store.AppendAsync(stored, Ct);

        Assert.Equal(AppendOutcome.Accepted, outcome);
    }

    [Fact]
    public async Task AppendAsync_StoreNotReachable_IsUnavailableAndNeverAccepted()
    {
        await using var unreachable = new ServiceCollection()
            .AddLogging()
            .AddSingleton(new MongoSettings())
            .AddMongoInfrastructure(
                "mongodb://127.0.0.1:1/?directConnection=true&serverSelectionTimeoutMS=500&connectTimeoutMS=500", "ready", TimeSpan.FromSeconds(1))
            .AddMongoMonolithicIngestion()
            .BuildServiceProvider();

        var outcome = await unreachable.GetRequiredService<IOccupancyEventStore>().AppendAsync(Event(Guid.CreateVersion7(), "free", At), Ct);

        Assert.Equal(AppendOutcome.Unavailable, outcome);
    }

    /// <summary>
    /// Decision 48a: only a confirmed write is accepted. A write concern the single node of the test cannot
    /// satisfy never confirms, so the first send is not accepted. As in PostgreSQL, the write itself stays, and
    /// whether a resend may be answered as a duplicate is decided by a majority read: on this one node the
    /// majority holds it, and the paused secondaries of the stack are where it does not (smoke-vmg).
    /// </summary>
    [Fact]
    [Trait("Scenario", "A2")]
    public async Task AppendAsync_CommitThatCannotBeConfirmed_IsUnavailableNotAccepted()
    {
        await using var unconfirmed = new VmgDatabase(mongo, writeConcern: "2");
        var stored = Event(Guid.CreateVersion7(), "occupied", At);
        var store = unconfirmed.Services.GetRequiredService<IOccupancyEventStore>();

        var outcome = await store.AppendAsync(stored, Ct);

        Assert.Equal(AppendOutcome.Unavailable, outcome);
    }

    private static OccupancyEvent Event(Guid eventId, string type, DateTimeOffset occurredAt, Guid? slotId = null, string? metadata = null) =>
        new(eventId, Guid.CreateVersion7(), slotId ?? Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), type, occurredAt, At, "magnetic-v1", metadata);

    private static BsonBinaryData Uuid(Guid id) => new(id, GuidRepresentation.Standard);

    private Task<long> CountEventsAsync() =>
        database.Collection("occupancy_events").CountDocumentsAsync(FilterDefinition<BsonDocument>.Empty, cancellationToken: Ct);

    private async Task<(string State, DateTimeOffset OccurredAt, Guid EventId)> StateAsync(Guid slotId)
    {
        var state = await database.Collection("slot_state").Find(new BsonDocument("_id", Uuid(slotId))).SingleAsync(Ct);
        return (
            state["state"].AsString,
            new DateTimeOffset(state["occurredAt"].ToUniversalTime(), TimeSpan.Zero),
            state["eventId"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard));
    }
}
