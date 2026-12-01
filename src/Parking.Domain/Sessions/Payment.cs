namespace Parking.Domain.Sessions;

/// <summary>The simulated payment of a session; one per session (spec section 5).</summary>
public sealed class Payment
{
    private Payment()
    {
    }

    public Guid Id { get; private set; }

    public Guid SessionId { get; private set; }

    public Guid PaymentMethodId { get; private set; }

    public decimal Amount { get; private set; }

    public DateTimeOffset PaidAt { get; private set; }

    internal static Payment Create(Guid sessionId, Guid paymentMethodId, decimal amount, DateTimeOffset paidAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            SessionId = sessionId,
            PaymentMethodId = paymentMethodId,
            Amount = amount,
            PaidAt = paidAt,
        };
}
