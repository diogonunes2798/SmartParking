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
/// Anything the database does not confirm is <see cref="AppendOutcome.Unavailable"/>, never accepted
/// (decision 48a). A wait for the synchronous replica that is cancelled, by the deadline or the caller,
/// commits locally and reports success with a warning, so a warning means unconfirmed. A duplicate is
/// answered only after a write of its own was confirmed, which puts the event it met on the replica too,
/// as H answers it only after a majority read. The deadline is H's <c>wtimeout</c>.
/// </summary>
internal sealed partial class PostgresOccupancyEventStore(NpgsqlDataSource dataSource, ILogger<PostgresOccupancyEventStore> logger)
    : IOccupancyEventStore
{
    private const int CommitTimeoutSeconds = 5;

    // A transactional message and nothing else: its commit waits for the replica like any other.
    private const string ConfirmSql = "SELECT pg_logical_emit_message(true, 'parking.confirm', '')";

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
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            var warned = false;
            connection.Notice += (_, received) => warned |= received.Notice.InvariantSeverity == "WARNING";
            await using var command = new NpgsqlCommand(AppendSql, connection) { CommandTimeout = CommitTimeoutSeconds };
            command.Parameters.AddWithValue(occupancyEvent.EventId);
            command.Parameters.AddWithValue(occupancyEvent.SensorId);
            command.Parameters.AddWithValue(occupancyEvent.SlotId);
            command.Parameters.AddWithValue(occupancyEvent.ParkId);
            command.Parameters.AddWithValue(occupancyEvent.ZoneId);
            command.Parameters.AddWithValue(occupancyEvent.Type);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, Milliseconds(occupancyEvent.OccurredAt));
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, Milliseconds(occupancyEvent.ReceivedAt));
            command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)occupancyEvent.SensorType ?? DBNull.Value);
            command.Parameters.AddWithValue(NpgsqlDbType.Json, (object?)occupancyEvent.MetadataJson ?? DBNull.Value);

            var inserted = (long)(await command.ExecuteScalarAsync(cancellationToken))! == 1;
            if (!inserted && !warned)
            {
                await using var confirm = new NpgsqlCommand(ConfirmSql, connection) { CommandTimeout = CommitTimeoutSeconds };
                await confirm.ExecuteScalarAsync(cancellationToken);
            }

            if (warned)
            {
                LogNotReplicated(logger, occupancyEvent.EventId);
                return AppendOutcome.Unavailable;
            }

            return inserted ? AppendOutcome.Accepted : AppendOutcome.Duplicate;
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            LogAppendFailed(logger, occupancyEvent.EventId, exception);
            return AppendOutcome.Unavailable;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was not confirmed by the synchronous replica; answering 503")]
    private static partial void LogNotReplicated(ILogger logger, Guid eventId);

    private static DateTime Milliseconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was not confirmed by PostgreSQL; answering 503")]
    private static partial void LogAppendFailed(ILogger logger, Guid eventId, Exception exception);
}
