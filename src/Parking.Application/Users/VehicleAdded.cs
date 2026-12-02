using Parking.Application.Messaging;

namespace Parking.Application.Users;

/// <summary>A vehicle added to a user. Identifiers only (Q15).</summary>
public sealed record VehicleAdded(Guid EventId, DateTimeOffset OccurredAt, Guid UserId, Guid VehicleId) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "vehicles.added";
}
