namespace Parking.Application.Republishing;

/// <summary>Messages the projectors have not finished: not yet delivered plus delivered but unacknowledged.</summary>
public interface IProjectionBacklog
{
    Task<long> GetAsync(CancellationToken cancellationToken);
}
