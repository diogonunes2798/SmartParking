namespace Parking.Application.Ingestion;

/// <summary>
/// Loads a history of events straight into the variant's event store (guião F5, step 7), used only
/// by the seeding tool. The events are stored as ingestion and projection leave them: already
/// projected, so nothing publishes or republishes them. An event already stored makes the call fail.
/// </summary>
public interface IOccupancyHistoryImport
{
    Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken);
}
