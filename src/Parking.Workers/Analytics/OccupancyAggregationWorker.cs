using Parking.Application.Analytics;

namespace Parking.Workers.Analytics;

/// <summary>
/// Runs the aggregation every <see cref="AggregationSettings.Interval"/> (spec section 7.4). A single
/// instance runs it (Q9a, <c>Workers:Singletons</c>). A failed run is logged and repeated on the next
/// tick; computing again is harmless.
/// </summary>
internal sealed partial class OccupancyAggregationWorker(
    OccupancyAggregator aggregator,
    AggregationSettings settings,
    TimeProvider clock,
    ILogger<OccupancyAggregationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var result = await aggregator.RunAsync(stoppingToken);
                if (result.LateBeforeArchive > 0)
                {
                    LogLate(logger, result.LateBeforeArchive);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): MongoDB or PostgreSQL unreachable.
                LogRunFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} events arrived for hours already archived; stored, but those hours are not recomputed")]
    private static partial void LogLate(ILogger logger, long count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Aggregation run failed; retrying on the next tick")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);
}
