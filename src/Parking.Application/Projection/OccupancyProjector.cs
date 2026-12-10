using Parking.Application.Diagnostics;

namespace Parking.Application.Projection;

/// <summary>
/// One projection pass (spec section 7.1, steps 5 to 7; F3-PROJ). The events of a batch are sent to
/// the state without waiting for one another (F5-PROJ-BATCH), which the projection allows because it
/// is idempotent and order-independent; when all have answered, <c>pending</c> is removed for the
/// whole batch, and only then is it acknowledged, so a crash at any point leaves the messages to be
/// delivered again; the script makes that harmless.
/// A stale or repeated event is acknowledged like any other (failure case 12). A malformed entry
/// is acknowledged without touching <c>pending</c>: the stored event stays the source of truth
/// and the republisher rebuilds the message from it. A Redis or MongoDB failure aborts the pass
/// without acknowledging; the next pass of the same instance starts from its own unacknowledged
/// history instead of waiting for another consumer to claim it (advisor point 4). One instance
/// runs one pass at a time.
/// </summary>
public sealed class OccupancyProjector(
    IOccupancyStreamConsumer stream,
    IOccupancyStateProjection projection,
    IPendingEvents pendingEvents,
    ProjectionSettings settings,
    ConsistencyMetrics metrics,
    TimeProvider clock)
{
    // True at start: a restarted consumer first finishes what it had read before stopping.
    private bool readOwnHistory = true;
    private DateTimeOffset lastClaim = DateTimeOffset.MinValue;

    public async Task<ProjectionResult> ProjectAsync(CancellationToken cancellationToken)
    {
        var completed = false;
        try
        {
            var result = ProjectionResult.Empty;
            if (readOwnHistory)
            {
                var own = await stream.ReadOwnPendingAsync(settings.BatchSize, cancellationToken);
                result += await ProcessAsync(own, cancellationToken);
                readOwnHistory = own.Count >= settings.BatchSize;
            }

            var now = clock.GetUtcNow();
            if (now - lastClaim >= settings.ClaimInterval)
            {
                lastClaim = now;
                result += await ProcessAsync(await stream.ClaimIdleAsync(settings.BatchSize, cancellationToken), cancellationToken);
            }

            result += await ProcessAsync(await stream.ReadNewAsync(settings.BatchSize, cancellationToken), cancellationToken);
            completed = true;
            return result;
        }
        finally
        {
            if (!completed)
            {
                readOwnHistory = true;
            }
        }
    }

    private async Task<ProjectionResult> ProcessAsync(OccupancyBatch batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return ProjectionResult.Empty;
        }

        // All are started before any is awaited, so they travel together and one fsync covers many.
        // WhenAll also waits for the rest when one fails: nothing is in flight when the pass aborts.
        var applies = new List<Task>(batch.Messages.Count);
        foreach (var message in batch.Messages)
        {
            applies.Add(ApplyAsync(message, cancellationToken));
        }

        await Task.WhenAll(applies);

        await pendingEvents.ClearAsync([.. batch.Messages.Select(message => message.EventId).Distinct()], cancellationToken);
        await stream.AcknowledgeAsync([.. batch.Messages.Select(message => message.MessageId), .. batch.MalformedIds], cancellationToken);
        return new ProjectionResult(batch.Count, batch.Messages.Count, batch.MalformedIds.Count);
    }

    // A method of its own so that each message keeps its own span: an async method does not leak
    // Activity.Current to its caller.
    private async Task ApplyAsync(OccupancyStreamMessage message, CancellationToken cancellationToken)
    {
        using var activity = ProjectionTelemetry.StartProcess(message);
        var outcome = await projection.ApplyAsync(message, cancellationToken);
        // The consistency window counts the first application only: a stale or repeated delivery
        // (a redelivery, a republish) comes long after the state was already visible (F3 step 12b).
        if (outcome is OccupancyApplyOutcome.Changed or OccupancyApplyOutcome.Applied)
        {
            metrics.RecordOccupancy(clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(message.ReceivedAtMs));
        }
    }
}
