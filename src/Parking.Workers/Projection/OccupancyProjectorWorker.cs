using Parking.Application.Projection;

namespace Parking.Workers.Projection;

/// <summary>
/// Runs projection passes back to back while there is work, and waits
/// <see cref="ProjectionSettings.PollInterval"/> after an empty pass or a failed one. A failure is
/// logged; the projector then resumes from its own unacknowledged history (F3-PROJ).
/// </summary>
internal sealed partial class OccupancyProjectorWorker(
    OccupancyProjector projector,
    ProjectionSettings settings,
    TimeProvider clock,
    ILogger<OccupancyProjectorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var idle = true;
            try
            {
                var result = await projector.ProjectAsync(stoppingToken);
                idle = result.Read == 0;
                if (result.Malformed > 0)
                {
                    LogMalformed(logger, result.Malformed);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): Redis or MongoDB unreachable.
                LogPassFailed(logger, exception);
            }

            if (idle)
            {
                await Task.Delay(settings.PollInterval, clock, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} malformed occupancy stream entries were acknowledged without projection")]
    private static partial void LogMalformed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Occupancy projection pass failed; retrying from this consumer's unacknowledged messages")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}
