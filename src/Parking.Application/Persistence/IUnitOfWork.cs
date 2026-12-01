namespace Parking.Application.Persistence;

/// <summary>
/// The transaction boundary of a command (data-access.md): every change registered through
/// the repositories, the audit log and the outbox in the same scope commits together, or
/// none does.
/// </summary>
public interface IUnitOfWork
{
    Task<CommitResult> CommitAsync(CancellationToken cancellationToken);
}
