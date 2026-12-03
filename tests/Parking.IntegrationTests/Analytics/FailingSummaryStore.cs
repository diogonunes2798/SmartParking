using Parking.Application.Analytics;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// The real summary store with one injected failure: after <see cref="FailAfter"/> more saves, the
/// next one throws without writing, as a lost connection between two chunks of a run would.
/// </summary>
internal sealed class FailingSummaryStore(IOccupancySummaryStore inner) : IOccupancySummaryStore
{
    public int? FailAfter { get; set; }

    public Task<AggregationState?> GetStateAsync(CancellationToken cancellationToken) => inner.GetStateAsync(cancellationToken);

    public Task SaveAsync(IReadOnlyCollection<OccupancyHour> hours, AggregationState state, CancellationToken cancellationToken)
    {
        if (FailAfter == 0)
        {
            FailAfter = null;
            throw new IOException("Injected failure between two chunks.");
        }

        FailAfter--;
        return inner.SaveAsync(hours, state, cancellationToken);
    }

    public Task<DateTimeOffset> AdvanceArchivedBoundaryAsync(DateTimeOffset boundary, CancellationToken cancellationToken) =>
        inner.AdvanceArchivedBoundaryAsync(boundary, cancellationToken);
}
