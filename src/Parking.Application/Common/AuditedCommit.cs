using Parking.Application.Auditing;
using Parking.Application.Messaging;
using Parking.Application.Persistence;
using Parking.Domain.Common;

namespace Parking.Application.Common;

/// <summary>
/// The tail every command shares (spec section 7.2): one audit entry and the command's outbox
/// events in the change's transaction, then one commit; a failed commit becomes its stable code.
/// </summary>
public sealed class AuditedCommit(IAuditLog audit, IOutbox outbox, IUnitOfWork unitOfWork)
{
    public async Task<Result<T>> CommitAsync<T>(
        T entity,
        string action,
        string entityType,
        Guid entityId,
        Guid? actorId,
        IReadOnlyList<OutboxEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentOutOfRangeException.ThrowIfZero(events.Count);

        object details = events.Count == 1 ? events[0] : events;
        audit.Record(new AuditRecord(action, entityType, entityId, actorId, events[0].OccurredAt, details));
        foreach (var outboxEvent in events)
        {
            outbox.Enqueue(outboxEvent);
        }

        var error = (await unitOfWork.CommitAsync(cancellationToken)).ToError();
        return error is null ? Result.Success(entity) : Result.Failure<T>(error);
    }
}
