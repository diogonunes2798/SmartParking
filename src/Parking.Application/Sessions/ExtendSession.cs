using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Sessions;

namespace Parking.Application.Sessions;

/// <summary>Moves the indicative planned end later (Q3); the amount still uses the real duration.</summary>
public sealed class ExtendSession(ISessionRepository sessions, AuditedCommit commit, TimeProvider clock)
{
    public async Task<Result<ParkingSession>> HandleAsync(
        Guid id, DateTimeOffset plannedEndAt, Guid userId, CancellationToken cancellationToken)
    {
        if (await sessions.GetForUpdateAsync(id, cancellationToken) is not { } session || session.UserId != userId)
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(ParkingSession), id));
        }

        var now = clock.GetUtcNow();
        var extended = session.Extend(plannedEndAt, now);
        if (!extended.IsSuccess)
        {
            return Result.Failure<ParkingSession>(extended.Error!);
        }

        return await commit.CommitAsync(
            session, "extended", nameof(ParkingSession), session.Id, userId, [SessionExtended.From(session, now)], cancellationToken);
    }
}
