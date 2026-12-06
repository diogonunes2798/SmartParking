namespace Parking.Application.Ingestion;

/// <summary>
/// Stores events of a history in bulk, as the variant keeps an event it has already applied: they
/// are not published or projected, so the state is rebuilt and the aggregation run afterwards.
/// An event that is already stored, or any other failed write, throws: the load starts again from
/// empty volumes.
/// </summary>
public interface IOccupancyEventImport
{
    /// <summary>Whether no event is stored: a history loads only into an empty log.</summary>
    Task<bool> IsEmptyAsync(CancellationToken cancellationToken);

    Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken);
}
