using Parking.Application.Rebuild;

namespace Parking.Workers.Rebuild;

/// <summary>
/// Checks the ready marker every <see cref="RebuildSettings.PollInterval"/>, from the start (a cold
/// start has no state either), and rebuilds when it is missing (spec section 7.3; F4-REBUILD). A
/// single instance runs it (Q9a, <c>Workers:Singletons</c>). A failure is logged and tried again.
/// </summary>
internal sealed partial class AvailabilityRebuildWorker(
    AvailabilityRebuilder rebuilder,
    RebuildSettings settings,
    TimeProvider clock,
    ILogger<AvailabilityRebuildWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.PollInterval, clock);
        do
        {
            try
            {
                if (await rebuilder.RunAsync(stoppingToken) is { } result)
                {
                    if (result.Completed)
                    {
                        LogRebuilt(logger, result.Parks, result.Slots, result.Events, result.Republished, result.Duration.TotalSeconds);
                    }
                    else
                    {
                        LogNotCompleted(logger, result.Stop);
                    }
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): a store unavailable.
                LogFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Availability state rebuilt: {Parks} parks, {Slots} slots, {Events} events, {Republished} messages republished, in {Seconds} s")]
    private static partial void LogRebuilt(ILogger logger, int parks, int slots, int events, int republished, double seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Availability rebuild not completed ({Stop}); it starts again")]
    private static partial void LogNotCompleted(ILogger logger, Application.Republishing.RepublishStop stop);

    [LoggerMessage(Level = LogLevel.Error, Message = "Availability rebuild failed; retrying")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
