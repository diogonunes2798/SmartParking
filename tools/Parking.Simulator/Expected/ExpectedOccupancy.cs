using Parking.Simulator.Generation;

namespace Parking.Simulator.Expected;

/// <summary>
/// The occupancy a correct system reports for a set of events, written from the specification and
/// the decisions, not from the prototype's code (guião F5, step 5):
/// an event counts once, by its <c>eventId</c> (A2); of the events of a slot in one millisecond the
/// one with the greatest canonical id counts (F3-PLAN); a slot is free before its first event
/// (spec section 7.3) and a repeated state is not a transition; every active slot has every hour
/// from that of the earliest event up to <c>until</c> (F4-3, F4-D5); a coarser period sums its hours
/// (Q12) and a group's rate is the ratio of its sums (F4-REPORT), to six decimals, half away from
/// zero (spec section 8, F5-5: a convention first set by the prototype's query, then made part of
/// the contract). It assumes one
/// aggregation over all the events and nothing archived, and it is written for small sets: it walks
/// every change of a slot for every hour.
/// </summary>
internal static class ExpectedOccupancy
{
    public static IReadOnlyList<ExpectedOccupancyRow> Rows(
        IReadOnlyList<ExpectedSlot> slots,
        IReadOnlyList<SimulatedEvent> events,
        DateTimeOffset until,
        Period period,
        Dimension dimension)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return [];
        }

        var from = Grouping.StartOf(Period.Hour, events.Min(e => e.OccurredAt));
        var changesOf = events.DistinctBy(e => e.EventId).GroupBy(e => e.SlotId).ToDictionary(group => group.Key, Changes);
        var totals = new Dictionary<(DateTimeOffset Period, string Key), (long OccupiedMs, long AvailableMs, long Transitions)>();

        foreach (var slot in slots.Where(slot => slot.Active))
        {
            var changes = changesOf.GetValueOrDefault(slot.SlotId) ?? [];
            var key = Grouping.KeyOf(dimension, slot);
            for (var hour = from; hour < until; hour = hour.AddHours(1))
            {
                var start = hour.ToUnixTimeMilliseconds();
                var end = hour.AddHours(1).ToUnixTimeMilliseconds();
                long occupied = 0;

                // The changes alternate, starting with "occupied": each pair bounds an occupied interval.
                for (var i = 0; i < changes.Count; i += 2)
                {
                    var became = changes[i];
                    var freed = i + 1 < changes.Count ? changes[i + 1] : long.MaxValue;
                    occupied += Math.Max(0, Math.Min(end, freed) - Math.Max(start, became));
                }

                var group = (Grouping.StartOf(period, hour), key);
                var total = totals.GetValueOrDefault(group);
                totals[group] = (total.OccupiedMs + occupied, total.AvailableMs + (end - start), total.Transitions + changes.Count(at => at >= start && at < end));
            }
        }

        return
        [
            .. totals
                .OrderBy(t => t.Key.Period).ThenBy(t => t.Key.Key, StringComparer.Ordinal)
                .Select(t => new ExpectedOccupancyRow(
                    t.Key.Period,
                    t.Key.Key,
                    t.Value.OccupiedMs / 1000m,
                    t.Value.AvailableMs / 1000m,
                    Math.Round((decimal)t.Value.OccupiedMs / t.Value.AvailableMs, 6, MidpointRounding.AwayFromZero),
                    t.Value.Transitions)),
        ];
    }

    /// <summary>The instants (ms) at which a slot's state changes, starting from free.</summary>
    private static List<long> Changes(IEnumerable<SimulatedEvent> events)
    {
        var latestOfInstant = events
            .GroupBy(e => e.OccurredAt.ToUnixTimeMilliseconds())
            .OrderBy(instant => instant.Key)
            .Select(instant => (At: instant.Key, Last: instant.MaxBy(e => e.EventId.ToString("D"), StringComparer.Ordinal)!));

        var changes = new List<long>();
        var occupied = false;
        foreach (var (at, last) in latestOfInstant)
        {
            var now = last.Type == OccupancyStates.Occupied;
            if (now != occupied)
            {
                changes.Add(at);
                occupied = now;
            }
        }

        return changes;
    }
}
