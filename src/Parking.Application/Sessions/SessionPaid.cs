using Parking.Application.Messaging;
using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

/// <summary>The simulated payment of a session (Q2). No card data: only the payment method's id.</summary>
public sealed record SessionPaid(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SessionId,
    Guid PaymentId,
    Guid SlotId,
    decimal Amount,
    DateTimeOffset PaidAt) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "sessions.paid";

    public static SessionPaid From(ParkingSession session, Payment payment, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, session.Id, payment.Id, session.SlotId, payment.Amount, payment.PaidAt);
}
