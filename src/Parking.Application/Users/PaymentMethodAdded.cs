using Parking.Application.Messaging;

namespace Parking.Application.Users;

/// <summary>A payment method added to a user. Identifiers only (Q15): never the token.</summary>
public sealed record PaymentMethodAdded(Guid EventId, DateTimeOffset OccurredAt, Guid UserId, Guid PaymentMethodId)
    : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "users.payment-method-added";
}
