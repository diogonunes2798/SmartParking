namespace Parking.Application.Messaging;

/// <summary>
/// A domain event written to the outbox in the command's transaction (spec section 7.2).
/// <see cref="Type"/> is the stable contract name stored with the message; a published type
/// is never renamed (add a new one instead). Payloads carry identifiers and non-personal
/// values only (decision Q15).
/// </summary>
public abstract record OutboxEvent(Guid EventId, DateTimeOffset OccurredAt)
{
    public abstract string Type { get; }
}
