namespace Parking.Application.Messaging;

/// <summary>
/// Commands write events through this interface, never to a bus (messaging.md). In variant
/// H the event becomes a row of messaging.outbox in the unit of work's transaction.
/// </summary>
public interface IOutbox
{
    void Enqueue(OutboxEvent outboxEvent);
}
