namespace Parking.Application.Ingestion;

/// <summary>
/// Stores an accepted sensor event. How the event reaches the projection is the variant's
/// business (H: MongoDB with <c>pending</c>, then the stream), so the port says nothing about it.
/// </summary>
public interface IOccupancyEventStore
{
    Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken);
}
