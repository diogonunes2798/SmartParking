using Parking.Application.Analytics;
using Parking.Domain.Common;

namespace Parking.Application.Ingestion;

/// <summary>
/// Loads a generated history straight into the event log (F5-PLAN): each event as received at the
/// instant it occurred, <see cref="BatchSize"/> at a time. The first aggregation run computes the
/// history from its events; a run before the end of the load would leave its watermark after events
/// still to be stored, so the load refuses to start once one has run, and fails if one ran
/// meanwhile. The workers are stopped during a load.
/// </summary>
public sealed class ImportOccupancyHistory(IOccupancyEventImport import, IOccupancySummaryStore summaries)
{
    public const int BatchSize = 5_000;

    /// <returns>The number of events stored.</returns>
    public async Task<Result<long>> HandleAsync(IEnumerable<OccupancyEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (await summaries.GetStateAsync(cancellationToken) is not null)
        {
            return AlreadyAggregated();
        }

        long stored = 0;
        foreach (var batch in events.Select(e => e with { ReceivedAt = e.OccurredAt }).Chunk(BatchSize))
        {
            await import.ImportAsync(batch, cancellationToken);
            stored += batch.Length;
        }

        return await summaries.GetStateAsync(cancellationToken) is null ? Result.Success(stored) : AlreadyAggregated();
    }

    private static Result<long> AlreadyAggregated() => Result.Failure<long>(new DomainError(
        IngestionErrors.HistoryAlreadyAggregated,
        "The aggregation has already run: a history loads only before it, into empty volumes."));
}
