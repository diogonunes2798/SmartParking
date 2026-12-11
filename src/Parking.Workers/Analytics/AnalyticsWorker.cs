using Parking.Application.Analytics;
using Parking.Application.DomainProjection;
using Parking.Application.Lifecycle;

namespace Parking.Workers.Analytics;

/// <summary>
/// One loop runs the aggregation every <see cref="AggregationSettings.Interval"/> and then, when
/// enabled and due, the lifecycle (spec section 7.4; F4-LIFE). In one loop they can never overlap: an
/// aggregation still holding the old archived boundary cannot compute hours whose events are being set
/// to expire. A single instance runs it (Q9a, <c>Workers:Singletons</c>). A failed run is logged and
/// repeated on the next tick; the lifecycle only follows an aggregation that succeeded.
/// </summary>
internal sealed partial class AnalyticsWorker(
    OccupancyAggregator aggregator,
    LifecycleRunner lifecycle,
    AggregationSettings aggregation,
    LifecycleSettings settings,
    TimeProvider clock,
    ILogger<AnalyticsWorker> logger,
    // Absent in the variants without an inbox.
    InboxRetention? inboxRetention = null) : BackgroundService
{
    private DateTimeOffset lastLifecycle = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(aggregation.Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var result = await aggregator.RunAsync(stoppingToken);
                if (result.LateBeforeArchive > 0)
                {
                    LogLate(logger, result.LateBeforeArchive);
                }

                var now = clock.GetUtcNow();
                if (settings.Enabled && now - lastLifecycle >= settings.Interval)
                {
                    lastLifecycle = now;
                    var run = await lifecycle.RunAsync(stoppingToken);
                    if (run.VerificationFailed)
                    {
                        LogVerificationFailed(logger);
                    }

                    if (run.Archived > 0)
                    {
                        LogArchived(logger, run.Archived);
                    }

                    if (inboxRetention is not null && await inboxRetention.RunAsync(stoppingToken) is var rows and > 0)
                    {
                        LogInboxPruned(logger, rows);
                    }
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): a store or the archive unavailable.
                LogRunFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} events arrived for hours already archived; stored, but those hours are not recomputed")]
    private static partial void LogLate(ILogger logger, long count);

    [LoggerMessage(Level = LogLevel.Error, Message = "An archive file failed verification; nothing from it expires")]
    private static partial void LogVerificationFailed(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Archived {Count} events and set them to expire")]
    private static partial void LogArchived(ILogger logger, long count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} inbox rows no stream entry can bring back")]
    private static partial void LogInboxPruned(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Aggregation or lifecycle run failed; retrying on the next tick")]
    private static partial void LogRunFailed(ILogger logger, Exception exception);
}
