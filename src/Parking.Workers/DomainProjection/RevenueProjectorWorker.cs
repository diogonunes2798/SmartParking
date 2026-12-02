using Parking.Application.DomainProjection;

namespace Parking.Workers.DomainProjection;

/// <summary>
/// Runs revenue projection passes back to back while there is work, and waits
/// <see cref="DomainProjectionSettings.PollInterval"/> after an empty or failed pass (F4-AGG). A
/// failure is logged; the projector then resumes from its own unacknowledged history, and the
/// ledger's inbox keeps a redelivery from adding twice.
/// </summary>
internal sealed partial class RevenueProjectorWorker(
    RevenueProjector projector,
    DomainProjectionSettings settings,
    TimeProvider clock,
    ILogger<RevenueProjectorWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var idle = true;
            try
            {
                var result = await projector.ProjectAsync(stoppingToken);
                idle = result.Pass.Read == 0;
                foreach (var messageId in result.UnreadablePayments)
                {
                    LogUnreadable(logger, messageId);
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Payment message {MessageId} has an unreadable payload; not recorded, so its outbox row is kept")]
    private static partial void LogUnreadable(ILogger logger, Guid messageId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Revenue projection pass failed; retrying from this consumer's unacknowledged messages")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}
