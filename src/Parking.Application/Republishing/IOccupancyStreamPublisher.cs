using Parking.Application.Ingestion;

namespace Parking.Application.Republishing;

/// <summary>Hands an accepted event to the projection; used by the ingestion and the republisher.</summary>
public interface IOccupancyStreamPublisher
{
    /// <summary>False when the stream did not take it in time; the event stays pending.</summary>
    Task<bool> TryPublishAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken);
}
