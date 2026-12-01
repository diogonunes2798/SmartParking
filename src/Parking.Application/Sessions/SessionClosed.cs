using Parking.Application.Messaging;
using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

/// <summary>
/// A session closed with its amount. The attributes the revenue aggregates group by (park,
/// zone, vehicle type) are added when F4 designs them; adding fields keeps the contract.
/// </summary>
public sealed record SessionClosed(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SessionId,
    Guid SlotId,
    Guid TariffId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    decimal Amount) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "sessions.closed";

    public static SessionClosed From(ParkingSession session, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, session.Id, session.SlotId, session.TariffId,
        session.StartedAt, session.EndedAt!.Value, session.Amount!.Value);
}
