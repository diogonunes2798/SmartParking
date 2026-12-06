using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Users;

namespace Parking.Application.Users;

/// <summary>
/// Adds a payment method with a fictitious token. No endpoint calls it (F2-USR); the seeding tool
/// does (F5-PLAN).
/// </summary>
public sealed class AddPaymentMethod(IUserDirectory users, AuditedCommit change, TimeProvider clock)
{
    public async Task<Result<PaymentMethod>> HandleAsync(
        Guid userId, PaymentMethodType type, string token, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        if (await users.GetUserForUpdateAsync(userId, cancellationToken) is null)
        {
            return Result.Failure<PaymentMethod>(ApplicationErrors.NotFound(nameof(User), userId));
        }

        var method = PaymentMethod.Create(userId, type, token);
        users.AddPaymentMethod(method);

        var added = new PaymentMethodAdded(Guid.CreateVersion7(), clock.GetUtcNow(), userId, method.Id);
        return await change.CommitAsync(method, "added", nameof(PaymentMethod), method.Id, actorId, [added], cancellationToken);
    }
}
