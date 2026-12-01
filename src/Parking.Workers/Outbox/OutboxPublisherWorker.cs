using Parking.Application.Messaging;

namespace Parking.Workers.Outbox;

/// <summary>
/// Runs the outbox publisher every <see cref="OutboxPublisherSettings.PollInterval"/>, draining
/// full batches in one tick. A failed pass is logged and retried on the next tick: the outbox
/// itself is the retry queue, so no other retry policy is needed.
/// </summary>
internal sealed partial class OutboxPublisherWorker(
    IServiceScopeFactory scopes,
    OutboxPublisherSettings settings,
    TimeProvider clock,
    ILogger<OutboxPublisherWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.PollInterval, clock);
        do
        {
            try
            {
                PublishResult result;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    result = await scope.ServiceProvider.GetRequiredService<OutboxPublisher>().PublishPendingAsync(stoppingToken);
                }
                while (result.MayHaveMore(settings.BatchSize) && !stoppingToken.IsCancellationRequested);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // Outermost boundary of the loop (error-handling.md): e.g. PostgreSQL unreachable.
                LogPassFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox publishing pass failed; retrying on the next tick")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}
