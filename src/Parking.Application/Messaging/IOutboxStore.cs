namespace Parking.Application.Messaging;

/// <summary>The publisher's view of the outbox (spec section 7.2, step 2).</summary>
public interface IOutboxStore
{
    /// <summary>Locks up to <paramref name="maxMessages"/> unpublished messages, oldest first, skipping rows another lease holds.</summary>
    Task<IOutboxLease> LeaseAsync(int maxMessages, CancellationToken cancellationToken);
}
