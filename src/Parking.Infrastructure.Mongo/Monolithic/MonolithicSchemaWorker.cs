using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>Creates the indexes at startup without holding it back; a commit that comes first waits for them.</summary>
internal sealed partial class MonolithicSchemaWorker(MonolithicSchema schema, ILogger<MonolithicSchemaWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await schema.EnsureAsync(stoppingToken);
                return;
            }
            catch (Exception exception) when (exception is MongoException or TimeoutException)
            {
                LogFailed(logger, exception);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The indexes could not be created yet; retrying")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
