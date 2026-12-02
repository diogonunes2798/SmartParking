using Parking.Application.Projection;

namespace Parking.Application.DomainProjection;

/// <summary>
/// The reading order of one pass of a consumer of stream:domain, shared by the projectors
/// (F3-PROJ, F3-DOMAIN): the first pass, and the pass after a failure, reads this consumer's own
/// unacknowledged history; then it claims entries other consumers left idle, and then reads new ones.
/// The caller's <c>process</c> records and acknowledges each batch. One instance runs one pass at a time.
/// </summary>
internal sealed class DomainStreamPass(IDomainStreamConsumer stream, DomainProjectionSettings settings, TimeProvider clock)
{
    private bool readOwnHistory = true;
    private DateTimeOffset lastClaim = DateTimeOffset.MinValue;

    public async Task<ProjectionResult> RunAsync(Func<DomainBatch, CancellationToken, Task> process, CancellationToken cancellationToken)
    {
        var completed = false;
        try
        {
            var result = ProjectionResult.Empty;
            if (readOwnHistory)
            {
                var own = await stream.ReadOwnPendingAsync(settings.BatchSize, cancellationToken);
                result += await ProcessAsync(own, process, cancellationToken);
                readOwnHistory = own.Count >= settings.BatchSize;
            }

            var now = clock.GetUtcNow();
            if (now - lastClaim >= settings.ClaimInterval)
            {
                lastClaim = now;
                result += await ProcessAsync(await stream.ClaimIdleAsync(settings.BatchSize, cancellationToken), process, cancellationToken);
            }

            result += await ProcessAsync(await stream.ReadNewAsync(settings.BatchSize, cancellationToken), process, cancellationToken);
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

    private static async Task<ProjectionResult> ProcessAsync(
        DomainBatch batch, Func<DomainBatch, CancellationToken, Task> process, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return ProjectionResult.Empty;
        }

        await process(batch, cancellationToken);
        return new ProjectionResult(batch.Count, batch.Messages.Count, batch.MalformedIds.Count);
    }
}
