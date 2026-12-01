namespace Parking.Application.Messaging;

/// <summary>The inbox of spec section 6.1: <c>messaging.inbox(consumer, message_id)</c>.</summary>
public interface IInbox
{
    /// <summary>Records that a consumer handled the messages; repeating it changes nothing.</summary>
    Task RecordAsync(string consumer, IReadOnlyCollection<Guid> messageIds, CancellationToken cancellationToken);
}
