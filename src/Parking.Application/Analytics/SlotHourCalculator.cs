namespace Parking.Application.Analytics;

/// <summary>
/// Occupied milliseconds and state changes of one slot over consecutive hours. The order is that of
/// the Lua script and the simulator: <c>occurredAt</c>, then the canonical event id; of the events of
/// one millisecond only the last one counts. A repeated state is not a change.
/// </summary>
internal static class SlotHourCalculator
{
    private static readonly long HourMs = (long)TimeSpan.FromHours(1).TotalMilliseconds;

    /// <summary>The state the events leave, or <paramref name="otherwise"/> when there are none.</summary>
    public static bool StateAfter(IEnumerable<SlotStateEvent> events, bool otherwise) =>
        Ordered(events).LastOrDefault()?.Occupied ?? otherwise;

    public static IEnumerable<(DateTimeOffset Hour, long OccupiedMs, int Transitions)> Hours(
        DateTimeOffset from, DateTimeOffset to, bool occupied, IEnumerable<SlotStateEvent> events)
    {
        var ordered = Ordered(events).ToList();
        var next = 0;
        for (var hour = from; hour < to; hour = hour.AddHours(1))
        {
            var start = hour.ToUnixTimeMilliseconds();
            var end = start + HourMs;
            var since = start;
            long occupiedMs = 0;
            var transitions = 0;
            while (next < ordered.Count && ordered[next].OccurredAt.ToUnixTimeMilliseconds() < end)
            {
                var at = ordered[next].OccurredAt.ToUnixTimeMilliseconds();
                while (next + 1 < ordered.Count && ordered[next + 1].OccurredAt.ToUnixTimeMilliseconds() == at)
                {
                    next++;
                }

                var state = ordered[next].Occupied;
                next++;
                if (state == occupied)
                {
                    continue;
                }

                occupiedMs += occupied ? at - since : 0;
                since = at;
                occupied = state;
                transitions++;
            }

            yield return (hour, occupiedMs + (occupied ? end - since : 0), transitions);
        }
    }

    private static IOrderedEnumerable<SlotStateEvent> Ordered(IEnumerable<SlotStateEvent> events) =>
        events.OrderBy(e => e.OccurredAt.ToUnixTimeMilliseconds()).ThenBy(e => e.EventId.ToString(), StringComparer.Ordinal);
}
