using Npgsql;
using NpgsqlTypes;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary>
/// V-PG: the aggregation's reads of ingest.occupancy_events. The watermark scan uses
/// <c>ix_occupancy_events_received</c>; the reads by slot use <c>ix_occupancy_events_slot_occurred</c>, the
/// latest instant of each with one lookup per slot of the same statement.
/// </summary>
internal sealed class PostgresOccupancyHistory(NpgsqlDataSource dataSource) : IOccupancyHistory
{
    private const string Columns = "e.slot_id, e.event_id, e.type = 'occupied', e.occurred_at";

    public async Task<IReadOnlyList<ReceivedSlotEvents>> ReceivedSinceAsync(
        DateTimeOffset receivedSince, DateTimeOffset countedAfter, DateTimeOffset? boundary, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT slot_id, min(occurred_at), count(*) FILTER (WHERE received_at > $2 AND occurred_at < $3)
            FROM ingest.occupancy_events
            WHERE received_at >= $1
            GROUP BY slot_id
            """);
        command.Parameters.Add(Instant(receivedSince));
        command.Parameters.Add(Instant(countedAfter));
        // No boundary: a null comparison counts nothing.
        command.Parameters.Add(boundary is { } limit ? Instant(limit) : new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var received = new List<ReceivedSlotEvents>();
        while (await reader.ReadAsync(cancellationToken))
        {
            received.Add(new ReceivedSlotEvents(reader.GetGuid(0), reader.GetFieldValue<DateTimeOffset>(1), reader.GetInt64(2)));
        }

        return received;
    }

    public async Task<IReadOnlyList<SlotStateEvent>> LatestBeforeAsync(
        IReadOnlyCollection<Guid> slotIds, DateTimeOffset instant, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {Columns}
            FROM unnest($1::uuid[]) AS s(id)
            CROSS JOIN LATERAL (
                SELECT max(occurred_at) AS at FROM ingest.occupancy_events WHERE slot_id = s.id AND occurred_at < $2) latest
            JOIN ingest.occupancy_events e ON e.slot_id = s.id AND e.occurred_at = latest.at
            """);
        command.Parameters.AddWithValue(slotIds.ToArray());
        command.Parameters.Add(Instant(instant));
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<SlotStateEvent>> BetweenAsync(
        IReadOnlyCollection<Guid> slotIds, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {Columns} FROM ingest.occupancy_events e
            WHERE e.slot_id = ANY($1) AND e.occurred_at >= $2 AND e.occurred_at < $3
            """);
        command.Parameters.AddWithValue(slotIds.ToArray());
        command.Parameters.Add(Instant(from));
        command.Parameters.Add(Instant(until));
        return await ReadAsync(command, cancellationToken);
    }

    private static async Task<List<SlotStateEvent>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<SlotStateEvent>();
        while (await reader.ReadAsync(cancellationToken))
        {
            events.Add(new SlotStateEvent(reader.GetGuid(0), reader.GetGuid(1), reader.GetBoolean(2), reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return events;
    }

    private static NpgsqlParameter Instant(DateTimeOffset instant) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = instant.UtcDateTime };
}
