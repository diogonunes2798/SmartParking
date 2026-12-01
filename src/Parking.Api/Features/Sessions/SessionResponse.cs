using Parking.Domain.Sessions;

namespace Parking.Api.Features.Sessions;

internal sealed record SessionResponse(
    Guid Id,
    Guid SlotId,
    Guid VehicleId,
    Guid TariffId,
    DateTimeOffset StartedAt,
    DateTimeOffset PlannedEndAt,
    DateTimeOffset? EndedAt,
    decimal? Amount,
    SessionStatus Status)
{
    public static SessionResponse From(ParkingSession session) => new(
        session.Id, session.SlotId, session.VehicleId, session.TariffId, session.StartedAt,
        session.PlannedEndAt, session.EndedAt, session.Amount, session.Status);
}
