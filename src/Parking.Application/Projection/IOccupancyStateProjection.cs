namespace Parking.Application.Projection;

/// <summary>Applies one event to the availability state; idempotent and order-independent.</summary>
public interface IOccupancyStateProjection
{
    Task ApplyAsync(OccupancyStreamMessage message, CancellationToken cancellationToken);
}
