using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo;

/// <summary>
/// Runs <see cref="MongoIndexInitializer"/> after the host starts, without blocking or stopping
/// it when MongoDB is down (readiness reports that), and retries every few seconds until it succeeds.
/// </summary>
internal sealed partial class MongoIndexWorker(MongoIndexInitializer initializer, TimeProvider clock, ILogger<MongoIndexWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await initializer.InitializeAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (exception is MongoException or TimeoutException)
            {
                LogInitializeFailed(logger, exception);
            }

            await Task.Delay(RetryDelay, clock, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "MongoDB indexes could not be created; retrying")]
    private static partial void LogInitializeFailed(ILogger logger, Exception exception);
}
