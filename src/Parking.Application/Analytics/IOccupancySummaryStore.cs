namespace Parking.Application.Analytics;

/// <summary>The occupancy aggregates and the aggregation's progress (spec sections 6.1 and 7.4).</summary>
public interface IOccupancySummaryStore
{
    Task<AggregationState?> GetStateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// In one transaction: writes the hour rows (an existing row keeps its park, zone and vehicle
    /// type), recomputes the day, week and month of every row from the level below, and saves the
    /// state. The archived boundary is never written here.
    /// </summary>
    Task SaveAsync(IReadOnlyCollection<OccupancyHour> hours, AggregationState state, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the archived boundary forward to <paramref name="boundary"/>, never back, and returns it.
    /// Only the lifecycle calls it, before setting any event to expire.
    /// </summary>
    Task<DateTimeOffset> AdvanceArchivedBoundaryAsync(DateTimeOffset boundary, CancellationToken cancellationToken);
}
