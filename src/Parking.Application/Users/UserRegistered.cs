using Parking.Application.Messaging;

namespace Parking.Application.Users;

/// <summary>A user registered. The identifier only (Q15).</summary>
public sealed record UserRegistered(Guid EventId, DateTimeOffset OccurredAt, Guid UserId) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "users.registered";
}
