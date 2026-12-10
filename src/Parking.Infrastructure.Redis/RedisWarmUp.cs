using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

/// <summary>
/// Opens the Redis connection at startup without blocking it (a BackgroundService runs after
/// the host starts) and without stopping the host when Redis is down: readiness reports it.
/// </summary>
internal sealed partial class RedisWarmUp(
    RedisConnection connection, [FromKeyedServices(RedisConnectionKeys.Reads)] RedisConnection reads, ILogger<RedisWarmUp> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await connection.GetAsync(stoppingToken);
            // The same connection unless the reads have their own, and an open one is returned at once.
            await reads.GetAsync(stoppingToken);
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogWarmUpFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis connection could not be opened at startup; it is retried on use")]
    private static partial void LogWarmUpFailed(ILogger logger, Exception exception);
}
