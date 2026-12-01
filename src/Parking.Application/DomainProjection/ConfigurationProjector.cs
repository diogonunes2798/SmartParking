using Parking.Application.Diagnostics;
using Parking.Application.Messaging;
using Parking.Application.Projection;

namespace Parking.Application.DomainProjection;

/// <summary>
/// One pass of the configuration projector (spec section 7.2, step 3; F3-DOMAIN). Each batch is
/// applied message by message, then recorded in the inbox, then acknowledged, so a crash at any
/// point leads to a redelivery that the versions in the Lua script and the inbox's own key make
/// harmless. Every message it receives is recorded, applied or not: an ignored message that stayed
/// out of the inbox would be republished by the reconciler for ever. That includes a known type with
/// an unreadable payload, which is logged by the projection (the bad payload is in the outbox row,
/// so recording is the only way to clear it; PostgreSQL stays the source of truth and the entity is
/// repaired by its next change or by the F5 rebuild). An entry without a readable envelope is
/// acknowledged without an inbox row: the outbox row is intact and the reconciler sends a good copy.
/// The first pass, and the pass after a failure, read this consumer's own unacknowledged history
/// (F3-PROJ). One instance runs one pass at a time.
/// </summary>
public sealed class ConfigurationProjector(
    IDomainStreamConsumer stream,
    IConfigurationProjection projection,
    IInbox inbox,
    DomainProjectionSettings settings,
    ConsistencyMetrics metrics,
    TimeProvider clock)
{
    /// <summary>The inbox name and the consumer group of this projector.</summary>
    public const string ConsumerName = "configuration";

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

    private async Task<ProjectionResult> ProcessAsync(DomainBatch batch, CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return ProjectionResult.Empty;
        }

        foreach (var message in batch.Messages)
        {
            if (await projection.ApplyAsync(message, cancellationToken) == ConfigurationOutcome.Applied)
            {
                metrics.RecordConfiguration(clock.GetUtcNow() - message.OccurredAt);
            }
        }

        await inbox.RecordAsync(ConsumerName, [.. batch.Messages.Select(message => message.MessageId).Distinct()], cancellationToken);
        await stream.AcknowledgeAsync([.. batch.Messages.Select(message => message.EntryId), .. batch.MalformedIds], cancellationToken);
        return new ProjectionResult(batch.Count, batch.Messages.Count, batch.MalformedIds.Count);
    }
}
