using Parking.Application.Analytics;

namespace Parking.Application.Rebuild;

/// <summary>
/// What the rebuild writes to the availability state (spec section 7.3; F4-REBUILD). Applying is
/// idempotent and order-independent, with the same rules the projectors use.
/// </summary>
public interface IAvailabilityRebuildStore
{
    Task<bool> IsReadyAsync(CancellationToken cancellationToken);

    /// <summary>Records that the rebuild holding this token is under way; losing the state loses the token.</summary>
    Task BeginAsync(string token, CancellationToken cancellationToken);

    /// <summary>Creates every missing consumer group of the streams, from their first entry.</summary>
    Task EnsureConsumerGroupsAsync(CancellationToken cancellationToken);

    Task ApplyParksAsync(IReadOnlyCollection<ParkSnapshot> parks, CancellationToken cancellationToken);

    Task ApplySlotsAsync(IReadOnlyCollection<SlotSnapshot> slots, CancellationToken cancellationToken);

    Task ApplyEventsAsync(IReadOnlyCollection<SlotStateEvent> events, CancellationToken cancellationToken);

    /// <summary>Marks the state ready, only if the token is still there; false otherwise.</summary>
    Task<bool> TryCompleteAsync(string token, CancellationToken cancellationToken);
}
