using Parking.Application.DomainProjection;

namespace Parking.Workers.DomainProjection;

/// <summary>
/// Runs configuration projection passes back to back while there is work, and waits
/// <see cref="DomainProjectionSettings.PollInterval"/> after an empty or failed pass. A failure is
/// logged; the projector then resumes from its own unacknowledged history (F3-DOMAIN).
/// </summary>
internal sealed partial class ConfigurationProjectorWorker(
    ConfigurationProjector projector,
    DomainProjectionSettings settings,
    TimeProvider clock,
    ILogger<ConfigurationProjectorWorker> logger) : BackgroundService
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
                // Outermost boundary of the loop (error-handling.md): Redis or PostgreSQL unreachable.
                LogPassFailed(logger, exception);
            }

            if (idle)
            {
                await Task.Delay(settings.PollInterval, clock, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} malformed domain stream entries were acknowledged without projection")]
    private static partial void LogMalformed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Configuration projection pass failed; retrying from this consumer's unacknowledged messages")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}
