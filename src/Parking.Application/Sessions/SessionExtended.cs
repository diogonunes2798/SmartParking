using Parking.Application.Messaging;
using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

public sealed record SessionExtended(Guid EventId, DateTimeOffset OccurredAt, Guid SessionId, DateTimeOffset PlannedEndAt)
    : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "sessions.extended";

    public static SessionExtended From(ParkingSession session, DateTimeOffset occurredAt) =>
        new(Guid.CreateVersion7(), occurredAt, session.Id, session.PlannedEndAt);
}
