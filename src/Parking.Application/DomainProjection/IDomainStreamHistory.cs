namespace Parking.Application.DomainProjection;

/// <summary>How far back stream:domain still reaches.</summary>
public interface IDomainStreamHistory
{
    /// <summary>The instant (ms) of the oldest entry still in the stream; null when it is empty or missing.</summary>
    Task<long?> OldestEntryMsAsync(CancellationToken cancellationToken);
}
