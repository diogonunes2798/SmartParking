using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Postgres.Ingestion;

/// <summary>
/// V-PG: ingest.rejected_events (A4), kept 30 days on the real clock like the TTL of variant H (F3-D8). A
/// store failure is logged and reported as false, so the event is still rejected (F3-D2).
/// </summary>
internal sealed partial class PostgresRejectedEventStore(NpgsqlDataSource dataSource, ILogger<PostgresRejectedEventStore> logger)
    : IRejectedEventStore
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public async Task<bool> TryRecordAsync(RejectedEvent rejected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rejected);

        try
        {
            await using var command = dataSource.CreateCommand(
                """
                INSERT INTO ingest.rejected_events (id, received_at, code, errors, body, body_length, truncated, expire_at)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
                """);
            command.Parameters.AddWithValue(rejected.Id);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, rejected.ReceivedAt.UtcDateTime);
            command.Parameters.AddWithValue(rejected.Code);
            command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(rejected.Errors));
            command.Parameters.AddWithValue(Encoding.UTF8.GetBytes(rejected.Body));
            command.Parameters.AddWithValue(rejected.BodyLength);
            command.Parameters.AddWithValue(rejected.Truncated);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, TimeProvider.System.GetUtcNow().Add(Retention).UtcDateTime);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            LogRecordFailed(logger, rejected.Id, rejected.Code, exception);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected event {RejectionId} ({Code}) was not recorded")]
    private static partial void LogRecordFailed(ILogger logger, Guid rejectionId, string code, Exception exception);
}
