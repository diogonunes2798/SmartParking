namespace Parking.Application.Analytics;

/// <summary>The stored occupancy events, as the aggregation reads them (spec section 7.4).</summary>
public interface IOccupancyHistory
{
    /// <summary>
    /// Per slot, the events received at or after <paramref name="receivedSince"/>.
    /// <see cref="ReceivedSlotEvents.BeforeBoundary"/> counts those received after
    /// <paramref name="countedAfter"/> with <c>occurredAt</c> before <paramref name="boundary"/>.
    /// </summary>
    Task<IReadOnlyList<ReceivedSlotEvents>> ReceivedSinceAsync(
        DateTimeOffset receivedSince, DateTimeOffset countedAfter, DateTimeOffset? boundary, CancellationToken cancellationToken);

    /// <summary>
    /// For each slot, the events at its latest <c>occurredAt</c> before <paramref name="instant"/>
    /// (more than one when they share the millisecond). A slot without earlier events has none.
    /// </summary>
    Task<IReadOnlyList<SlotStateEvent>> LatestBeforeAsync(
        IReadOnlyCollection<Guid> slotIds, DateTimeOffset instant, CancellationToken cancellationToken);

    /// <summary>The events of the slots with <c>from &lt;= occurredAt &lt; until</c>, in no particular order.</summary>
    Task<IReadOnlyList<SlotStateEvent>> BetweenAsync(
        IReadOnlyCollection<Guid> slotIds, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken);
}
