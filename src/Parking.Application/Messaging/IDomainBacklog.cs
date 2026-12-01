namespace Parking.Application.Messaging;

/// <summary>The backlog of one consumer group of stream:domain: not yet delivered plus delivered but unacknowledged.</summary>
public interface IDomainBacklog
{
    Task<long> GetAsync(string consumer, CancellationToken cancellationToken);
}
