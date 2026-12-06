namespace Parking.Application.Ingestion;

/// <summary>
/// Stores events of a history in bulk, as the variant keeps an event it has already applied: they
/// are not published or projected, so the state is rebuilt and the aggregation run afterwards.
/// An event that is already stored, or any other failed write, throws: the load starts again from
/// empty volumes.
/// </summary>
public interface IOccupancyEventImport
{
    Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken);
}
