using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Parking.Infrastructure.Postgres.Ingestion;

/// <summary>
/// V-PG: deletes the rejected events past their 30 days, which the TTL of variant H does by itself,
/// whether or not the lifecycle is on. On the real clock, as that TTL (F3-D8), and in bounded batches.
/// </summary>
internal sealed partial class RejectedEventPurge(NpgsqlDataSource dataSource, ILogger<RejectedEventPurge> logger) : BackgroundService
{
    private const int BatchSize = 1000;

    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    public async Task<long> PurgeAsync(CancellationToken cancellationToken)
    {
        long deleted = 0;
        int batch;
        do
        {
            await using var command = dataSource.CreateCommand(
                """
                DELETE FROM ingest.rejected_events WHERE id IN (
                    SELECT id FROM ingest.rejected_events WHERE expire_at <= $1 ORDER BY expire_at LIMIT $2)
                """);
            command.Parameters.AddWithValue(TimeProvider.System.GetUtcNow().UtcDateTime);
            command.Parameters.AddWithValue(BatchSize);
            batch = await command.ExecuteNonQueryAsync(cancellationToken);
            deleted += batch;
        }
        while (batch == BatchSize);

        return deleted;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await PurgeAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
            {
                LogPurgeFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Expired rejected events were not deleted; trying again later")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception);
}
