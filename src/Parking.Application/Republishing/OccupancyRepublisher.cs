namespace Parking.Application.Republishing;

/// <summary>
/// One republishing round (spec section 7.1, step 7; F3-REPUB). It walks the events still
/// <c>pending</c> after <see cref="RepublisherSettings.Age"/>, oldest first, in batches of
/// <see cref="RepublisherSettings.BatchSize"/>, and adds each to the stream again. The round keeps
/// going while stale events remain, so an outage's backlog clears at the projector's pace, not at
/// one batch per interval; the backlog gate, checked before every batch, does the throttling
/// (advisor point 1). It stops at the first event the stream does not take. Nothing is written to
/// the event (stored events are immutable): an in-memory cursor on <c>receivedAt</c> moves past
/// what was republished and returns to the start when a batch comes back short, so each stale
/// event is sent at most once per sweep. Events that share the last millisecond of a full batch
/// wait for the next sweep; a restart starts the sweep again from the oldest. Republishing an event
/// that is still in flight only causes a duplicate delivery, which the Lua script ignores.
/// </summary>
public sealed class OccupancyRepublisher(
    IStalePendingEvents staleEvents,
    IProjectionBacklog backlog,
    IOccupancyStreamPublisher publisher,
    RepublisherSettings settings,
    TimeProvider clock)
{
    private DateTimeOffset? cursor;

    public async Task<RepublishResult> RepublishAsync(CancellationToken cancellationToken)
    {
        var receivedBefore = clock.GetUtcNow() - settings.Age;
        var republished = 0;
        while (true)
        {
            if (await backlog.GetAsync(cancellationToken) > settings.MaxBacklog)
            {
                return new RepublishResult(republished, RepublishStop.Backlog);
            }

            var batch = await staleEvents.ListAsync(receivedBefore, cursor, settings.BatchSize, cancellationToken);
            foreach (var stale in batch)
            {
                if (!await publisher.TryPublishAsync(stale, cancellationToken))
                {
                    return new RepublishResult(republished, RepublishStop.PublishFailed);
                }

                cursor = stale.ReceivedAt;
                republished++;
            }

            if (batch.Count < settings.BatchSize)
            {
                cursor = null;
                return new RepublishResult(republished, RepublishStop.Drained);
            }
        }
    }
}
