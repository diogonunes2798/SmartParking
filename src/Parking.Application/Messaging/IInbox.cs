namespace Parking.Application.Messaging;

/// <summary>The inbox of spec section 6.1: <c>messaging.inbox(consumer, message_id)</c>.</summary>
public interface IInbox
{
    /// <summary>
    /// Records that a consumer handled the messages. Repeating it only moves each row's stream
    /// position forward, to the latest copy seen.
    /// </summary>
    Task RecordAsync(string consumer, IReadOnlyCollection<InboxReceipt> receipts, CancellationToken cancellationToken);
}
