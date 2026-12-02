using Parking.Application.Analytics;
using Parking.Application.Messaging;
using Parking.Application.Republishing;

namespace Parking.Application.Rebuild;

/// <summary>
/// Rebuilds the availability state when it is not marked ready (spec section 7.3; H1; F4-REBUILD):
/// token, consumer groups, configuration from the source of truth, every event at each slot's latest
/// instant (more than one on a tie, and the apply rules pick the winner), the outbox messages some
/// consumer has not recorded, republished at once (F4-D6), and only then the ready marker. While the
/// marker is missing the API answers 503, and the projectors go on consuming: applying is
/// order-independent. Nothing is marked ready if any step fails or the state is lost again.
/// </summary>
public sealed class AvailabilityRebuilder(
    IAvailabilityRebuildStore store,
    IAvailabilityConfigurationSource configuration,
    IOccupancyHistory history,
    OutboxReconciler reconciler,
    TimeProvider clock)
{
    private const int SlotsPerQuery = 500;

    // Not the clock: the projector applies any occurredAt, so the rebuild must read any too.
    private static readonly DateTimeOffset Always = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Null when the state is already ready and nothing was done.</summary>
    public async Task<RebuildResult?> RunAsync(CancellationToken cancellationToken)
    {
        if (await store.IsReadyAsync(cancellationToken))
        {
            return null;
        }

        var started = clock.GetTimestamp();
        var token = Guid.CreateVersion7().ToString("N");
        await store.BeginAsync(token, cancellationToken);
        await store.EnsureConsumerGroupsAsync(cancellationToken);

        var parks = await configuration.ListParksAsync(cancellationToken);
        await store.ApplyParksAsync(parks, cancellationToken);
        var slots = await configuration.ListSlotsAsync(cancellationToken);
        await store.ApplySlotsAsync(slots, cancellationToken);

        var events = 0;
        foreach (var chunk in slots.Select(slot => slot.SlotId).Chunk(SlotsPerQuery))
        {
            var latest = await history.LatestBeforeAsync(chunk, Always, cancellationToken);
            await store.ApplyEventsAsync(latest, cancellationToken);
            events += latest.Count;
        }

        var reconciled = await reconciler.ReconcileAsync(TimeSpan.Zero, cancellationToken);
        // A full backlog leaves the rest to the periodic reconciler; a refused publication does not.
        var completed = reconciled.Stop != RepublishStop.PublishFailed && await store.TryCompleteAsync(token, cancellationToken);
        return new RebuildResult(completed, parks.Count, slots.Count, events, reconciled.Republished, reconciled.Stop, clock.GetElapsedTime(started));
    }
}
