using Parking.Simulator.Generation;

namespace Parking.UnitTests.Simulator;

/// <summary>The history the short J1 trial seeds (F4-J1): the same in both halves, whatever the ids.</summary>
public sealed class HistoryPlanTests
{
    private static readonly HistoryOptions Options =
        new(Seed: 42, Start: new DateTimeOffset(2026, 8, 4, 0, 0, 0, TimeSpan.Zero), Days: 30, Slots: 5, EventsPerSlotPerDay: 12);

    [Fact]
    public void Create_Window_EveryEventInsideItAndEverySlotCoversIt()
    {
        var slots = Slots(Options.Slots);

        var events = HistoryPlan.Create(slots, Options);

        Assert.All(events, e => Assert.InRange(e.OccurredAt, Options.Start, Options.End.AddMilliseconds(-1)));
        // The longest dwell is twice the mean one: a slot that stops earlier did not cover the window.
        Assert.All(
            events.GroupBy(e => e.SlotId),
            slot => Assert.True(slot.Max(e => e.OccurredAt) > Options.End.AddHours(-4), "the slot stops before the end"));
        Assert.Equal(Options.Slots, events.Select(e => e.SlotId).Distinct().Count());
        var expected = Options.Slots * Options.Days * Options.EventsPerSlotPerDay;
        Assert.InRange(events.Count, expected * 9 / 10, expected * 11 / 10);
        Assert.Equal(events.Count, events.Select(e => e.EventId).Distinct().Count());
    }

    [Fact]
    public void Create_SameSeedOtherIds_SameInstantsStatesAndEventIds()
    {
        var first = HistoryPlan.Create(Slots(Options.Slots), Options);
        var second = HistoryPlan.Create(Slots(Options.Slots), Options);

        Assert.NotEqual(first[0].SlotId, second[0].SlotId);
        Assert.Equal(
            first.Select(e => (e.EventId, e.Type, e.OccurredAt)),
            second.Select(e => (e.EventId, e.Type, e.OccurredAt)));
    }

    private static List<SimulatedSlot> Slots(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => new SimulatedSlot(Guid.CreateVersion7(), Guid.CreateVersion7()))];
}
