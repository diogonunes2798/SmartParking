using Parking.Application.Diagnostics;

namespace Parking.Application.Analytics;

/// <summary>
/// One aggregation run (spec section 7.4; F4-D1, F4-D5, F4-AGG). It computes every hour that closed
/// since the last run, for every active slot, with or without events; and it computes again, from the
/// hour of the earliest one, the hours of the slots that received events since the last run (with an
/// overlap), never before the archived boundary. Computing an hour again from the same events gives
/// the same row, so an interrupted or repeated run is harmless. The watermark, and an earlier start of
/// the history, move only with the last commit of a run. A slot without earlier events is free (spec
/// section 7.3). The slot's park, zone, type and active flag are those at aggregation time: no history
/// of configuration is kept. One instance runs one pass at a time.
/// </summary>
public sealed class OccupancyAggregator(
    IAnalyticsSlotSource slots,
    IOccupancyHistory history,
    IOccupancySummaryStore store,
    AggregationSettings settings,
    AnalyticsMetrics metrics,
    TimeProvider clock)
{
    private static readonly long HourMs = (long)TimeSpan.FromHours(1).TotalMilliseconds;

    public async Task<AggregationResult> RunAsync(CancellationToken cancellationToken)
    {
        var startedAt = clock.GetUtcNow();
        var closedEnd = FloorHour(startedAt - settings.SettleDelay);
        var state = await store.GetStateAsync(cancellationToken);
        var received = await history.ReceivedSinceAsync(
            state is null ? DateTimeOffset.UnixEpoch : state.ReceivedWatermark - settings.Overlap,
            state?.ReceivedWatermark ?? DateTimeOffset.UnixEpoch,
            state?.ArchivedBefore,
            cancellationToken);
        if (state is null && received.Count == 0)
        {
            return new AggregationResult(0, 0);
        }

        var catalog = await slots.ListAsync(cancellationToken);
        var floor = state?.ArchivedBefore ?? DateTimeOffset.UnixEpoch;
        var earliest = received.Count == 0 ? closedEnd : FloorHour(received.Min(slot => slot.EarliestOccurredAt));
        var from = state is null ? Max(earliest, floor) : Max(Min(state.From, earliest), floor);
        var until = state?.Until ?? from;
        var end = Max(closedEnd, until);

        // The first hour each slot needs: the hours not computed yet (all of them for events older than
        // anything computed so far, which extend the history of every slot), or the hour of its late events.
        var newFrom = state is not null && from < state.From ? from : until;
        var lateStart = received.ToDictionary(slot => slot.SlotId, slot => Max(FloorHour(slot.EarliestOccurredAt), floor));
        var needed = catalog.ToDictionary(
            slot => slot.SlotId,
            slot => lateStart.TryGetValue(slot.SlotId, out var first) ? Min(first, newFrom) : newFrom);

        var written = 0;
        // An earlier start is saved only with the last commit: saved sooner, a run after an interruption
        // would take the extension as done and leave the other slots without those hours.
        var savedFrom = state is not null && from < state.From ? state.From : from;
        var progress = new AggregationState(savedFrom, until, state?.ReceivedWatermark ?? DateTimeOffset.UnixEpoch, state?.ArchivedBefore);
        var chunkStart = needed.Count == 0 ? end : needed.Values.Min();
        while (chunkStart < end)
        {
            var chunkEnd = Min(chunkStart.AddHours(settings.ChunkHours), end);
            List<AnalyticsSlot> inChunk = [.. catalog.Where(slot => needed[slot.SlotId] < chunkEnd)];
            var rows = await ComputeAsync(inChunk, needed, chunkStart, chunkEnd, cancellationToken);
            progress = progress with { Until = Max(progress.Until, chunkEnd) };
            await store.SaveAsync(rows, progress, cancellationToken);
            written += rows.Count;
            chunkStart = chunkEnd;
        }

        await store.SaveAsync([], progress with { From = from, ReceivedWatermark = startedAt }, cancellationToken);
        var late = received.Sum(slot => slot.BeforeBoundary);
        metrics.RecordLateBeforeArchive(late);
        return new AggregationResult(written, late);
    }

    private async Task<List<OccupancyHour>> ComputeAsync(
        List<AnalyticsSlot> chunkSlots,
        Dictionary<Guid, DateTimeOffset> needed,
        DateTimeOffset chunkStart,
        DateTimeOffset chunkEnd,
        CancellationToken cancellationToken)
    {
        var rows = new List<OccupancyHour>();
        if (chunkSlots.Count == 0)
        {
            return rows;
        }

        Guid[] ids = [.. chunkSlots.Select(slot => slot.SlotId)];
        var before = (await history.LatestBeforeAsync(ids, chunkStart, cancellationToken)).ToLookup(e => e.SlotId);
        var events = (await history.BetweenAsync(ids, chunkStart, chunkEnd, cancellationToken)).ToLookup(e => e.SlotId);
        foreach (var slot in chunkSlots)
        {
            var initial = SlotHourCalculator.StateAfter(before[slot.SlotId], otherwise: false);
            foreach (var (hour, occupiedMs, transitions) in SlotHourCalculator.Hours(chunkStart, chunkEnd, initial, events[slot.SlotId]))
            {
                if (hour >= needed[slot.SlotId])
                {
                    rows.Add(new OccupancyHour(
                        hour, slot.SlotId, slot.ParkId, slot.ZoneId, slot.VehicleType, occupiedMs, HourMs, transitions, slot.IsActive));
                }
            }
        }

        return rows;
    }

    private static DateTimeOffset FloorHour(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
