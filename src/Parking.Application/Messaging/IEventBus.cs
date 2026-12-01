namespace Parking.Application.Messaging;

/// <summary>
/// Publishes outbox messages to the bus (messaging.md). Returns false when the bus refused or
/// could not be reached, so the message stays pending; cancellation propagates.
/// </summary>
public interface IEventBus
{
    Task<bool> TryPublishAsync(OutboxEnvelope message, CancellationToken cancellationToken);
}
