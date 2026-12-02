using Parking.Application.Messaging;

namespace Parking.Application.Users;

/// <summary>A user's personal data erased. The identifier only (Q15).</summary>
public sealed record PersonalDataErased(Guid EventId, DateTimeOffset OccurredAt, Guid UserId) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "users.personal-data-erased";
}
