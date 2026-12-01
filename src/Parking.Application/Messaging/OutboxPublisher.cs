namespace Parking.Application.Messaging;

/// <summary>
/// One publishing pass (spec section 7.2, step 2): lease the oldest unpublished messages, send
/// them to the bus in order, mark each as published only after the bus accepted it, then commit.
/// The pass stops at the first refusal, so order holds and a Redis outage is not hammered; the
/// next pass retries. Cancellation rolls the lease back without counting an attempt. A crash
/// after a send and before the commit republishes the message: delivery is at least once and
/// consumers deduplicate by messageId (decision F2-PUBLISHER).
/// </summary>
public sealed class OutboxPublisher(IOutboxStore store, IEventBus bus, TimeProvider clock, OutboxPublisherSettings settings)
{
    public async Task<PublishResult> PublishPendingAsync(CancellationToken cancellationToken)
    {
        await using var lease = await store.LeaseAsync(settings.BatchSize, cancellationToken);

        var published = 0;
        foreach (var message in lease.Messages)
        {
            if (!await bus.TryPublishAsync(message, cancellationToken))
            {
                lease.MarkFailed(message.Id);
                break;
            }

            lease.MarkPublished(message.Id, clock.GetUtcNow());
            published++;
        }

        await lease.CommitAsync(cancellationToken);
        return new PublishResult(lease.Messages.Count, published);
    }
}
