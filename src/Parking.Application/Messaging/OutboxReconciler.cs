using Parking.Application.Republishing;

namespace Parking.Application.Messaging;

/// <summary>
/// One reconciliation round (spec section 7.2, step 4; Q10; F3-DOMAIN). It publishes again, in
/// bounded batches, the messages published more than <see cref="OutboxReconcilerSettings.Age"/>
/// ago that some consumer of <see cref="OutboxConsumers.All"/> has not recorded in the inbox, which
/// covers a lost Redis, a cut by MAXLEN and a promoted replica that lagged. Paging is by
/// (<c>published_at</c>, id): the publisher stamps one instant per pass, so paging by the instant
/// alone would stop after the first full batch. Before each batch the backlog of every consumer
/// group is checked, so a stopped consumer does not receive the whole outbox again on every round
/// while MAXLEN trims real entries. The round ends by deleting the messages every consumer recorded.
/// Messages republished while still in flight only cause duplicate deliveries.
/// What the inbox does not cover: an inbox row for the configuration consumer asserts a write that
/// lives in Redis; after a Redis loss only the rebuild, which loads the configuration from
/// PostgreSQL (spec section 7.3), restores it, not this reconciler (F3-DOMAIN).
/// </summary>
public sealed class OutboxReconciler(
    IOutboxReconciliationStore store,
    IEventBus bus,
    IDomainBacklog backlog,
    OutboxReconcilerSettings settings,
    TimeProvider clock)
{
    public Task<OutboxReconcileResult> ReconcileAsync(CancellationToken cancellationToken) =>
        ReconcileAsync(settings.Age, cancellationToken);

    /// <summary>One round with another age; the rebuild uses zero (F4-D6).</summary>
    public async Task<OutboxReconcileResult> ReconcileAsync(TimeSpan age, CancellationToken cancellationToken)
    {
        var publishedBefore = clock.GetUtcNow() - age;
        var (republished, stop) = await RepublishAsync(publishedBefore, cancellationToken);

        var deleted = 0;
        int batch;
        do
        {
            batch = await store.DeleteDeliveredAsync(OutboxConsumers.All, settings.BatchSize, cancellationToken);
            deleted += batch;
        }
        while (batch >= settings.BatchSize);

        return new OutboxReconcileResult(republished, deleted, stop);
    }

    private async Task<(int Republished, RepublishStop Stop)> RepublishAsync(DateTimeOffset publishedBefore, CancellationToken cancellationToken)
    {
        var republished = 0;
        (DateTimeOffset PublishedAt, Guid Id)? cursor = null;
        while (true)
        {
            foreach (var consumer in OutboxConsumers.All)
            {
                if (await backlog.GetAsync(consumer, cancellationToken) > settings.MaxBacklog)
                {
                    return (republished, RepublishStop.Backlog);
                }
            }

            var batch = await store.ListUndeliveredAsync(publishedBefore, cursor, OutboxConsumers.All, settings.BatchSize, cancellationToken);
            foreach (var published in batch)
            {
                if (!await bus.TryPublishAsync(published.Message, cancellationToken))
                {
                    return (republished, RepublishStop.PublishFailed);
                }

                cursor = (published.PublishedAt, published.Message.Id);
                republished++;
            }

            if (batch.Count < settings.BatchSize)
            {
                return (republished, RepublishStop.Drained);
            }
        }
    }
}
