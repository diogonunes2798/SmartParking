namespace Parking.Application.DomainProjection;

/// <summary>One consumer of the configuration group on stream:domain; a lost group is recreated by the implementation.</summary>
public interface IDomainStreamConsumer
{
    Task<DomainBatch> ReadOwnPendingAsync(int count, CancellationToken cancellationToken);

    Task<DomainBatch> ClaimIdleAsync(int count, CancellationToken cancellationToken);

    Task<DomainBatch> ReadNewAsync(int count, CancellationToken cancellationToken);

    Task AcknowledgeAsync(IReadOnlyCollection<string> entryIds, CancellationToken cancellationToken);
}
