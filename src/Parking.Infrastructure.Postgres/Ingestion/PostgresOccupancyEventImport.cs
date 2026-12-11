using Npgsql;
using NpgsqlTypes;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Postgres.Ingestion;

/// <summary>
/// V-PG: a history loads with one binary COPY per batch into ingest.occupancy_events and, in the same
/// transaction, the state of each of its slots, by the ordering rules of an event received (there is no
/// rebuild to compute it later). An event already stored, or any other failure, throws and keeps nothing
/// of the batch.
/// </summary>
internal sealed class PostgresOccupancyEventImport(NpgsqlDataSource dataSource) : IOccupancyEventImport
{
    public async Task<bool> IsEmptyAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT NOT EXISTS (SELECT 1 FROM ingest.occupancy_events)");
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task ImportAsync(IReadOnlyList<OccupancyEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var copy = await connection.BeginBinaryImportAsync(
            """
            COPY ingest.occupancy_events
                (event_id, sensor_id, slot_id, park_id, zone_id, type, occurred_at, received_at, sensor_type, metadata)
            FROM STDIN (FORMAT BINARY)
            """,
            cancellationToken))
        {
            foreach (var stored in events)
            {
                await copy.StartRowAsync(cancellationToken);
                await copy.WriteAsync(stored.EventId, NpgsqlDbType.Uuid, cancellationToken);
                await copy.WriteAsync(stored.SensorId, NpgsqlDbType.Uuid, cancellationToken);
                await copy.WriteAsync(stored.SlotId, NpgsqlDbType.Uuid, cancellationToken);
                await copy.WriteAsync(stored.ParkId, NpgsqlDbType.Uuid, cancellationToken);
                await copy.WriteAsync(stored.ZoneId, NpgsqlDbType.Uuid, cancellationToken);
                await copy.WriteAsync(stored.Type, NpgsqlDbType.Text, cancellationToken);
                await copy.WriteAsync(Milliseconds(stored.OccurredAt), NpgsqlDbType.TimestampTz, cancellationToken);
                await copy.WriteAsync(Milliseconds(stored.ReceivedAt), NpgsqlDbType.TimestampTz, cancellationToken);
                await WriteOptionalAsync(copy, stored.SensorType, NpgsqlDbType.Text, cancellationToken);
                await WriteOptionalAsync(copy, stored.MetadataJson, NpgsqlDbType.Jsonb, cancellationToken);
            }

            await copy.CompleteAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO ingest.slot_state AS s (slot_id, state, occurred_at, event_id)
            SELECT DISTINCT ON (slot_id) slot_id, type, occurred_at, event_id
            FROM ingest.occupancy_events
            WHERE event_id = ANY($1)
            ORDER BY slot_id, occurred_at DESC, event_id DESC
            ON CONFLICT (slot_id) DO UPDATE
            SET state = EXCLUDED.state, occurred_at = EXCLUDED.occurred_at, event_id = EXCLUDED.event_id
            WHERE (s.occurred_at, s.event_id) < (EXCLUDED.occurred_at, EXCLUDED.event_id)
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue(events.Select(stored => stored.EventId).ToArray());
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task WriteOptionalAsync(NpgsqlBinaryImporter copy, string? value, NpgsqlDbType type, CancellationToken cancellationToken)
    {
        if (value is null)
        {
            await copy.WriteNullAsync(cancellationToken);
        }
        else
        {
            await copy.WriteAsync(value, type, cancellationToken);
        }
    }

    private static DateTime Milliseconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
}
