using Parking.Application.Auditing;
using Parking.Application.Messaging;
using Parking.Application.Persistence;
using Parking.Domain.Common;

namespace Parking.Application.Common;

/// <summary>
/// The tail every configuration command shares (spec section 7.2): audit entry and outbox
/// event in the change's transaction, then one commit.
/// </summary>
public sealed class ConfigurationChange(IAuditLog audit, IOutbox outbox, IUnitOfWork unitOfWork)
{
    public async Task<Result<T>> CommitAsync<T>(
        T entity,
        string action,
        string entityType,
        Guid entityId,
        Guid? actorId,
        OutboxEvent changed,
        CancellationToken cancellationToken)
    {
        audit.Record(new AuditRecord(action, entityType, entityId, actorId, changed.OccurredAt, changed));
        outbox.Enqueue(changed);

        var error = (await unitOfWork.CommitAsync(cancellationToken)).ToError();
        return error is null ? Result.Success(entity) : Result.Failure<T>(error);
    }
}
