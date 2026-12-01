using Parking.Application.Common;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Sessions;
using Parking.Domain.Users;

namespace Parking.Application.Sessions;

/// <summary>Pays a closed session (Q2). One payment per session (unique index and version token).</summary>
public sealed class PaySession(ISessionRepository sessions, IUserDirectory users, AuditedCommit commit, TimeProvider clock)
{
    public async Task<Result<ParkingSession>> HandleAsync(
        Guid id, Guid paymentMethodId, Guid userId, CancellationToken cancellationToken)
    {
        if (await sessions.GetForUpdateAsync(id, cancellationToken) is not { } session || session.UserId != userId)
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(ParkingSession), id));
        }

        if (!await CloseSession.OwnsPaymentMethodAsync(users, paymentMethodId, userId, cancellationToken))
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(PaymentMethod), paymentMethodId));
        }

        var now = clock.GetUtcNow();
        var paid = session.Pay(paymentMethodId, now);
        if (!paid.IsSuccess)
        {
            return Result.Failure<ParkingSession>(paid.Error!);
        }

        sessions.AddPayment(paid.Value);

        return await commit.CommitAsync(
            session, "paid", nameof(ParkingSession), session.Id, userId, [SessionPaid.From(session, paid.Value, now)], cancellationToken);
    }
}
