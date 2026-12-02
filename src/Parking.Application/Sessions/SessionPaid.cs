using Parking.Application.Messaging;
using Parking.Domain.Common;
using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

/// <summary>
/// The simulated payment of a session (Q2). No card data: only the payment method's id. The park,
/// zone and vehicle type are those fixed when the session opened; revenue aggregates by them (F4-D4).
/// </summary>
public sealed record SessionPaid(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SessionId,
    Guid PaymentId,
    Guid SlotId,
    decimal Amount,
    DateTimeOffset PaidAt,
    Guid ParkId,
    Guid ZoneId,
    VehicleType VehicleType) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "sessions.paid";

    public static SessionPaid From(ParkingSession session, Payment payment, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, session.Id, payment.Id, session.SlotId, payment.Amount, payment.PaidAt,
        session.ParkId, session.ZoneId, session.VehicleType);
}
