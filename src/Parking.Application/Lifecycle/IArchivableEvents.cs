namespace Parking.Application.Lifecycle;

/// <summary>The stored events as the lifecycle sees them (F4-LIFE).</summary>
public interface IArchivableEvents
{
    /// <summary>
    /// In batches of at most <paramref name="batchSize"/>, the events of the slots that are older than
    /// <paramref name="occurredBefore"/>, applied (not pending), not yet set to expire, received before
    /// <paramref name="receivedBefore"/>, and older than their slot's anchor: every event at the slot's
    /// latest instant before <paramref name="occurredBefore"/> is kept (F4-D2).
    /// </summary>
    IAsyncEnumerable<IReadOnlyList<ArchivableEvent>> SelectAsync(
        IReadOnlyCollection<Guid> slotIds,
        DateTimeOffset occurredBefore,
        DateTimeOffset receivedBefore,
        int batchSize,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sets exactly these events to expire, by the real clock (the TTL monitor ignores any other);
    /// those already set keep their instant. Durable like every write. Returns how many were set.
    /// </summary>
    Task<long> MarkExpiredAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken);
}
