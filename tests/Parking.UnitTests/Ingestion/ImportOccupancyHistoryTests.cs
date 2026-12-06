using Parking.Application.Analytics;
using Parking.Application.Ingestion;

namespace Parking.UnitTests.Ingestion;

public sealed class ImportOccupancyHistoryTests
{
    [Fact]
    public async Task HandleAsync_AggregationRunsDuringTheLoad_Fails()
    {
        var summaries = new SummaryStore();
        var import = new Import(onImport: () => summaries.State = new AggregationState(
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, ArchivedBefore: null));
        var occupancyEvent = new OccupancyEvent(
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
            "occupied", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null);

        var result = await new ImportOccupancyHistory(import, summaries).HandleAsync([occupancyEvent], TestContext.Current.CancellationToken);

        Assert.Equal(IngestionErrors.HistoryAlreadyAggregated, result.Error?.Code);
    }

    private sealed class Import(Action onImport) : IOccupancyEventImport
    {
        public Task<bool> IsEmptyAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        public Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken)
        {
            onImport();
            return Task.CompletedTask;
        }
    }

    private sealed class SummaryStore : IOccupancySummaryStore
    {
        public AggregationState? State { get; set; }

        public Task<AggregationState?> GetStateAsync(CancellationToken cancellationToken) => Task.FromResult(State);

        public Task SaveAsync(IReadOnlyCollection<OccupancyHour> hours, AggregationState state, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DateTimeOffset> AdvanceArchivedBoundaryAsync(DateTimeOffset boundary, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
