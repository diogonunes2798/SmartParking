using Parking.Application.Analytics;
using Parking.Application.Diagnostics;

namespace Parking.Application.Lifecycle;

/// <summary>
/// One lifecycle run (spec section 7.4; F4-D1, F4-D2, F4-LIFE). Only the TTL monitor deletes, and
/// only what has <c>expireAt</c>, so that is the one step with no way back. In order: finish the
/// batches an earlier run left (without selecting again); advance the archived boundary, never past
/// what the aggregation computed and always before any event is set to expire, so those hours are
/// never computed again from missing events; then, batch by batch, export, read the file back, and
/// set to expire exactly the ids read from the verified file. A failure at any point leaves the
/// events as they were. It must never run at the same time as the aggregation: one loop runs both.
/// </summary>
public sealed class LifecycleRunner(
    IArchivableEvents events,
    IEventArchive archive,
    IArchiveCatalog catalog,
    IOccupancySummaryStore summaries,
    IAnalyticsSlotSource slots,
    AggregationSettings aggregation,
    LifecycleSettings settings,
    AnalyticsMetrics metrics,
    TimeProvider clock)
{
    public async Task<LifecycleResult> RunAsync(CancellationToken cancellationToken)
    {
        if (!settings.Enabled || await summaries.GetStateAsync(cancellationToken) is not { } state)
        {
            return new LifecycleResult(0, VerificationFailed: false);
        }

        long archived = 0;
        var failed = false;
        foreach (var unfinished in await catalog.ListUnfinishedAsync(cancellationToken))
        {
            var marked = await VerifyAndMarkAsync(unfinished, cancellationToken);
            failed |= marked is null;
            archived += marked ?? 0;
        }

        var cutoff = clock.GetUtcNow().ToUniversalTime().AddDays(-settings.RetentionDays);
        cutoff = new DateTimeOffset(cutoff.Year, cutoff.Month, cutoff.Day, cutoff.Hour, 0, 0, TimeSpan.Zero);
        var boundary = await summaries.AdvanceArchivedBoundaryAsync(cutoff < state.Until ? cutoff : state.Until, cancellationToken);

        Guid[] slotIds = [.. (await slots.ListAsync(cancellationToken)).Select(slot => slot.SlotId)];
        var receivedBefore = state.ReceivedWatermark - aggregation.Overlap;
        await foreach (var batch in events.SelectAsync(slotIds, boundary, receivedBefore, settings.BatchSize, cancellationToken))
        {
            var file = await archive.WriteAsync(batch, cancellationToken);
            var exported = new ArchiveBatch(Guid.CreateVersion7(), ArchiveBatchState.Exported, file, boundary);
            await catalog.AddAsync(exported, cancellationToken);
            if (await VerifyAndMarkAsync(exported, cancellationToken) is not { } marked)
            {
                // A disk that writes what cannot be read back: stop here and try again next run.
                return new LifecycleResult(archived, VerificationFailed: true);
            }

            archived += marked;
        }

        return new LifecycleResult(archived, failed);
    }

    /// <summary>Marks the events of a batch whose file matches its manifest; null when it does not.</summary>
    private async Task<long?> VerifyAndMarkAsync(ArchiveBatch batch, CancellationToken cancellationToken)
    {
        var content = await archive.ReadAsync(batch.File.FileName, cancellationToken);
        if (content is null
            || content.Count != batch.File.Count
            || content.Sha256 != batch.File.Sha256
            || content.EventIds.Distinct().Count() != batch.File.Count)
        {
            await catalog.SetStateAsync(batch.Id, ArchiveBatchState.Failed, cancellationToken);
            return null;
        }

        await catalog.SetStateAsync(batch.Id, ArchiveBatchState.Verified, cancellationToken);
        var marked = await events.MarkExpiredAsync(content.EventIds, cancellationToken);
        await catalog.SetStateAsync(batch.Id, ArchiveBatchState.Marked, cancellationToken);
        metrics.RecordArchived(marked);
        return marked;
    }
}
