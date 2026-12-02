using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Users;

namespace Parking.Application.Users;

/// <summary>
/// Registers a user with name and e-mail, encrypted before the entity exists. No endpoint calls it
/// (F4-SEC keeps F2-USR); tests do.
/// </summary>
public sealed class RegisterDriver(IUserDirectory users, IPersonalDataProtector protector, AuditedCommit change, TimeProvider clock)
{
    public async Task<Result<User>> HandleAsync(string name, string email, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        var user = User.Register(protector.Protect(name), protector.Protect(email));
        users.AddUser(user);

        var registered = new UserRegistered(Guid.CreateVersion7(), clock.GetUtcNow(), user.Id);
        return await change.CommitAsync(user, "registered", nameof(User), user.Id, actorId, [registered], cancellationToken);
    }
}
