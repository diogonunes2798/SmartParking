using Parking.Application.Ingestion;

namespace Parking.Application.Republishing;

/// <summary>Stored events still waiting for the projection (spec section 7.1, step 7).</summary>
public interface IStalePendingEvents
{
    /// <summary>
    /// Pending events received before <paramref name="receivedBefore"/> and after
    /// <paramref name="receivedAfter"/> (all when null), oldest <c>receivedAt</c> first.
    /// </summary>
    Task<IReadOnlyList<OccupancyEvent>> ListAsync(
        DateTimeOffset receivedBefore, DateTimeOffset? receivedAfter, int limit, CancellationToken cancellationToken);
}
