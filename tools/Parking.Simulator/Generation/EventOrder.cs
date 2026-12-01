namespace Parking.Simulator.Generation;

/// <summary>
/// The order the projection must follow (spec section 7.1, step 5): later <c>occurredAt</c> wins;
/// a tie is broken by the canonical lowercase <c>eventId</c>, compared ordinally (plan F3-PLAN).
/// </summary>
internal static class EventOrder
{
    public static int Compare(SimulatedEvent left, SimulatedEvent right)
    {
        var byTime = left.OccurredAt.CompareTo(right.OccurredAt);
        return byTime != 0
            ? byTime
            : string.CompareOrdinal(left.EventId.ToString("D"), right.EventId.ToString("D"));
    }
}
