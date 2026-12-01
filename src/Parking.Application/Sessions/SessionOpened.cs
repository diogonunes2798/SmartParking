using Parking.Application.Messaging;
using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

/// <summary>A session opened (spec section 7.2). Identifiers only (Q15).</summary>
public sealed record SessionOpened(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SessionId,
    Guid SlotId,
    Guid VehicleId,
    Guid UserId,
    Guid TariffId,
    DateTimeOffset StartedAt,
    DateTimeOffset PlannedEndAt) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "sessions.opened";

    public static SessionOpened From(ParkingSession session, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, session.Id, session.SlotId, session.VehicleId, session.UserId,
        session.TariffId, session.StartedAt, session.PlannedEndAt);
}
