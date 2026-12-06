using Parking.Application.Messaging;

namespace Parking.Application.Users;

/// <summary>A payment method added to a user. Identifiers only, never the token (Q15).</summary>
public sealed record PaymentMethodAdded(Guid EventId, DateTimeOffset OccurredAt, Guid UserId, Guid PaymentMethodId) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "payment-methods.added";
}
