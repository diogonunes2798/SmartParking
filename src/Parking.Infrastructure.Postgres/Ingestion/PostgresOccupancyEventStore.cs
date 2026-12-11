using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Postgres.Ingestion;

/// <summary>
/// V-PG: one statement, hence one transaction and one synchronous commit, inserts the event and moves the
/// state of its slot (F6). The rules are those of variant H's Lua script: a known <c>eventId</c> changes
/// nothing; the state advances only with a newer <c>occurredAt</c> or, on a tie, a larger <c>eventId</c>
/// (uuid order is the byte order of its text). Instants are kept to the millisecond, as in variant H.
/// Anything the database does not confirm is <see cref="AppendOutcome.Unavailable"/>, never accepted.
/// </summary>
internal sealed partial class PostgresOccupancyEventStore(NpgsqlDataSource dataSource, ILogger<PostgresOccupancyEventStore> logger)
    : IOccupancyEventStore
{
    private const string AppendSql =
        """
        WITH inserted AS (
            INSERT INTO ingest.occupancy_events
                (event_id, sensor_id, slot_id, park_id, zone_id, type, occurred_at, received_at, sensor_type, metadata)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
            ON CONFLICT (event_id) DO NOTHING
            RETURNING slot_id, type, occurred_at, event_id),
        applied AS (
            INSERT INTO ingest.slot_state AS s (slot_id, state, occurred_at, event_id)
            SELECT slot_id, type, occurred_at, event_id FROM inserted
            ON CONFLICT (slot_id) DO UPDATE
            SET state = EXCLUDED.state, occurred_at = EXCLUDED.occurred_at, event_id = EXCLUDED.event_id
            WHERE (s.occurred_at, s.event_id) < (EXCLUDED.occurred_at, EXCLUDED.event_id))
        SELECT count(*) FROM inserted
        """;

    public async Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        try
        {
            await using var command = dataSource.CreateCommand(AppendSql);
            command.Parameters.AddWithValue(occupancyEvent.EventId);
            command.Parameters.AddWithValue(occupancyEvent.SensorId);
            command.Parameters.AddWithValue(occupancyEvent.SlotId);
            command.Parameters.AddWithValue(occupancyEvent.ParkId);
            command.Parameters.AddWithValue(occupancyEvent.ZoneId);
            command.Parameters.AddWithValue(occupancyEvent.Type);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, Milliseconds(occupancyEvent.OccurredAt));
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, Milliseconds(occupancyEvent.ReceivedAt));
            command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)occupancyEvent.SensorType ?? DBNull.Value);
            command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, (object?)occupancyEvent.MetadataJson ?? DBNull.Value);

            return (long)(await command.ExecuteScalarAsync(cancellationToken))! == 1
                ? AppendOutcome.Accepted
                : AppendOutcome.Duplicate;
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            LogAppendFailed(logger, occupancyEvent.EventId, exception);
            return AppendOutcome.Unavailable;
        }
    }

    private static DateTime Milliseconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was not confirmed by PostgreSQL; answering 503")]
    private static partial void LogAppendFailed(ILogger logger, Guid eventId, Exception exception);
}
