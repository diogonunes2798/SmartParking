using Parking.Application.Messaging;
using Parking.Application.Republishing;

namespace Parking.Workers.DomainProjection;

/// <summary>
/// Runs a reconciliation round every <see cref="OutboxReconcilerSettings.Interval"/> (spec section
/// 7.2, step 4; Q10). A failed round is logged and retried on the next tick. In the compose
/// topology it runs on Workers instance 1 only (Q9a, wired in step 12); more instances would only
/// cause duplicate deliveries, which the consumers ignore.
/// </summary>
internal sealed partial class OutboxReconcilerWorker(
    OutboxReconciler reconciler,
    OutboxReconcilerSettings settings,
    TimeProvider clock,
    ILogger<OutboxReconcilerWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var result = await reconciler.ReconcileAsync(stoppingToken);
                if (result.Republished > 0 || result.Deleted > 0 || result.Stop != RepublishStop.Drained)
                {
                    LogRound(logger, result.Republished, result.Deleted, result.Stop);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): PostgreSQL or Redis unreachable.
                LogRoundFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox reconciliation: republished {Republished}, deleted {Deleted}; stopped: {Stop}")]
    private static partial void LogRound(ILogger logger, int republished, int deleted, RepublishStop stop);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox reconciliation round failed; retrying on the next tick")]
    private static partial void LogRoundFailed(ILogger logger, Exception exception);
}
