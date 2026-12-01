namespace Parking.Domain.Users;

/// <summary>A payment method with a fictitious token; card data is never stored (spec section 5).</summary>
public sealed class PaymentMethod
{
    private PaymentMethod()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public PaymentMethodType Type { get; private set; }

    public string Token { get; private set; } = string.Empty;

    public static PaymentMethod Create(Guid userId, PaymentMethodType type, string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        return new PaymentMethod { Id = Guid.CreateVersion7(), UserId = userId, Type = type, Token = token };
    }
}
