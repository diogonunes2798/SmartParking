using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Users;

namespace Parking.Application.Users;

/// <summary>
/// Erasure (spec section 9; F4-SEC): removes the user's name and e-mail and each vehicle's plate and
/// index. The user, vehicles, sessions, payments and the fictitious payment token stay; an open
/// session does not prevent it. Repeating it succeeds, and each request is audited.
/// </summary>
public sealed class ErasePersonalData(IUserDirectory users, AuditedCommit change, TimeProvider clock)
{
    public async Task<Result<User>> HandleAsync(Guid userId, Guid? actorId, CancellationToken cancellationToken)
    {
        if (await users.GetUserForUpdateAsync(userId, cancellationToken) is not { } user)
        {
            return Result.Failure<User>(ApplicationErrors.NotFound(nameof(User), userId));
        }

        user.ErasePersonalData();
        foreach (var vehicle in await users.ListVehiclesForUpdateAsync(userId, cancellationToken))
        {
            vehicle.ErasePersonalData();
        }

        var erased = new PersonalDataErased(Guid.CreateVersion7(), clock.GetUtcNow(), user.Id);
        return await change.CommitAsync(user, "erased", nameof(User), user.Id, actorId, [erased], cancellationToken);
    }
}
