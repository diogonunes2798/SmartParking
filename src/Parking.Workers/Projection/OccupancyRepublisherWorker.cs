using Parking.Application.Republishing;

namespace Parking.Workers.Projection;

/// <summary>
/// Runs a republishing round every <see cref="RepublisherSettings.Interval"/> (spec section 7.1,
/// step 7). A failed round is logged and retried on the next tick. In the compose topology it runs
/// on Workers instance 1 only (Q9a, wired in step 12); more instances would only cause duplicate
/// deliveries, which the Lua script ignores.
/// </summary>
internal sealed partial class OccupancyRepublisherWorker(
    OccupancyRepublisher republisher,
    RepublisherSettings settings,
    TimeProvider clock,
    ILogger<OccupancyRepublisherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var result = await republisher.RepublishAsync(stoppingToken);
                if (result.Republished > 0 || result.Stop != RepublishStop.Drained)
                {
                    LogRound(logger, result.Republished, result.Stop);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): MongoDB or Redis unreachable.
                LogRoundFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Republished {Count} pending occupancy events; stopped: {Stop}")]
    private static partial void LogRound(ILogger logger, int count, RepublishStop stop);

    [LoggerMessage(Level = LogLevel.Error, Message = "Republishing round failed; retrying on the next tick")]
    private static partial void LogRoundFailed(ILogger logger, Exception exception);
}
