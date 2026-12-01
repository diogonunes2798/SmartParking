using Parking.Application.Common;
using Parking.Application.Messaging;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Sessions;
using Parking.Domain.Users;

namespace Parking.Application.Sessions;

/// <summary>
/// Closes a session and, when a payment method is given, pays it in the same command
/// (spec section 9, Q2). Calculation, payment, states Closed and Paid, audit entry and outbox
/// messages commit in one transaction (B2). Under concurrency the session's version token
/// lets one close win; the others answer stale-version or sessions.invalid-state (B3, Q17).
/// </summary>
public sealed class CloseSession(
    ISessionRepository sessions,
    ITariffRepository tariffs,
    IUserDirectory users,
    AuditedCommit commit,
    TimeProvider clock)
{
    public async Task<Result<ParkingSession>> HandleAsync(
        Guid id, Guid? paymentMethodId, Guid userId, CancellationToken cancellationToken)
    {
        if (await sessions.GetForUpdateAsync(id, cancellationToken) is not { } session || session.UserId != userId)
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(ParkingSession), id));
        }

        if (session.Status != SessionStatus.Open)
        {
            return Result.Failure<ParkingSession>(SessionErrors.InvalidState(session.Status, "closed"));
        }

        if (paymentMethodId is { } methodId && !await OwnsPaymentMethodAsync(users, methodId, userId, cancellationToken))
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(PaymentMethod), methodId));
        }

        var tariff = await tariffs.GetAsync(session.TariffId, cancellationToken)
            ?? throw new InvalidOperationException($"Session {session.Id} references missing tariff {session.TariffId}.");

        var now = clock.GetUtcNow();
        var closed = session.Close(now, tariff);
        if (!closed.IsSuccess)
        {
            return Result.Failure<ParkingSession>(closed.Error!);
        }

        List<OutboxEvent> events = [SessionClosed.From(session, now)];
        if (paymentMethodId is { } paidWith)
        {
            var payment = session.Pay(paidWith, now).Value;
            sessions.AddPayment(payment);
            events.Add(SessionPaid.From(session, payment, now));
        }

        return await commit.CommitAsync(session, "closed", nameof(ParkingSession), session.Id, userId, events, cancellationToken);
    }

    internal static async Task<bool> OwnsPaymentMethodAsync(
        IUserDirectory users, Guid paymentMethodId, Guid userId, CancellationToken cancellationToken) =>
        await users.GetPaymentMethodAsync(paymentMethodId, cancellationToken) is { } method && method.UserId == userId;
}
