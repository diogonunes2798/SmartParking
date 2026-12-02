using Npgsql;
using NpgsqlTypes;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary>
/// <c>analytics.occupancy_{hour,day,week,month}</c> and <c>analytics.aggregation_state</c> with
/// explicit SQL (F4-D5, F4-AGG). One transaction per save. Hour rows are keyed by (hour, slot) and
/// keep the park, zone and type they were first written with; a slot that may not create rows only
/// updates the existing ones. Days are summed from hours, weeks and months from days, only for the
/// periods and slots touched, so each level is the sum of the one below (Q12). Buckets are UTC
/// whatever the session's time zone (Q13). Used by the single aggregator instance.
/// </summary>
internal sealed class PostgresOccupancySummaryStore(NpgsqlDataSource dataSource) : IOccupancySummaryStore
{
    private const string HourInput =
        """
        unnest($1::timestamptz[], $2::uuid[], $3::uuid[], $4::uuid[], $5::text[], $6::bigint[], $7::bigint[], $8::int[], $9::boolean[])
            AS n(period_start, slot_id, park_id, zone_id, vehicle_type, occupied_ms, available_ms, transitions, can_create)
        """;

    private const string UpdateSql =
        $"""
        UPDATE analytics.occupancy_hour AS t
        SET occupied_seconds = n.occupied_ms / 1000.0, available_seconds = n.available_ms / 1000.0, transitions = n.transitions
        FROM {HourInput}
        WHERE t.period_start = n.period_start AND t.slot_id = n.slot_id
        """;

    private const string InsertSql =
        $"""
        INSERT INTO analytics.occupancy_hour
            (period_start, slot_id, park_id, zone_id, vehicle_type, occupied_seconds, available_seconds, transitions)
        SELECT n.period_start, n.slot_id, n.park_id, n.zone_id, n.vehicle_type, n.occupied_ms / 1000.0, n.available_ms / 1000.0, n.transitions
        FROM {HourInput}
        WHERE n.can_create
        ON CONFLICT (period_start, slot_id) DO NOTHING
        """;

    private const string StateSql =
        """
        INSERT INTO analytics.aggregation_state (id, aggregated_from, aggregated_until, received_watermark)
        VALUES (1, $1, $2, $3)
        ON CONFLICT (id) DO UPDATE
        SET aggregated_from = $1, aggregated_until = $2, received_watermark = $3
        """;

    public async Task<AggregationState?> GetStateAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT aggregated_from, aggregated_until, received_watermark, archived_before FROM analytics.aggregation_state");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new AggregationState(
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetFieldValue<DateTimeOffset>(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3))
            : null;
    }

    public async Task SaveAsync(IReadOnlyCollection<OccupancyHour> hours, AggregationState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hours);
        ArgumentNullException.ThrowIfNull(state);

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (hours.Count > 0)
        {
            await WriteHoursAsync(connection, transaction, UpdateSql, hours, cancellationToken);
            await WriteHoursAsync(connection, transaction, InsertSql, hours, cancellationToken);

            Guid[] slotIds = [.. hours.Select(hour => hour.SlotId).Distinct()];
            var first = hours.Min(hour => hour.PeriodStart);
            var last = hours.Max(hour => hour.PeriodStart);
            await RollUpAsync(connection, transaction, "day", "hour", slotIds, first, last, cancellationToken);
            await RollUpAsync(connection, transaction, "week", "day", slotIds, first, last, cancellationToken);
            await RollUpAsync(connection, transaction, "month", "day", slotIds, first, last, cancellationToken);
        }

        await using (var command = new NpgsqlCommand(StateSql, connection, transaction))
        {
            command.Parameters.Add(Instant(state.From));
            command.Parameters.Add(Instant(state.Until));
            command.Parameters.Add(Instant(state.ReceivedWatermark));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<DateTimeOffset> AdvanceArchivedBoundaryAsync(DateTimeOffset boundary, CancellationToken cancellationToken)
    {
        // GREATEST ignores the null of a boundary never set.
        await using var command = dataSource.CreateCommand(
            "UPDATE analytics.aggregation_state SET archived_before = GREATEST(archived_before, $1) RETURNING archived_before");
        command.Parameters.Add(Instant(boundary));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : throw new InvalidOperationException("The archived boundary cannot be set before the first aggregation.");
    }

    private static async Task WriteHoursAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, IReadOnlyCollection<OccupancyHour> hours, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(Array(NpgsqlDbType.TimestampTz, hours.Select(h => h.PeriodStart.UtcDateTime).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, hours.Select(h => h.SlotId).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, hours.Select(h => h.ParkId).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, hours.Select(h => h.ZoneId).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Text, hours.Select(h => h.VehicleType.ToString()).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Bigint, hours.Select(h => h.OccupiedMilliseconds).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Bigint, hours.Select(h => h.AvailableMilliseconds).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Integer, hours.Select(h => h.Transitions).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Boolean, hours.Select(h => h.CanCreate).ToArray()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Recomputes the periods of <paramref name="level"/> that contain [first, last] from the level below.</summary>
    private static async Task RollUpAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string level,
        string source,
        Guid[] slotIds,
        DateTimeOffset first,
        DateTimeOffset last,
        CancellationToken cancellationToken)
    {
        // level and source are constants of this class, never input. The upper bound is the start of
        // the period after the one holding "last", computed on the UTC wall clock.
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO analytics.occupancy_{level}
                (period_start, slot_id, park_id, zone_id, vehicle_type, occupied_seconds, available_seconds, transitions)
            SELECT date_trunc('{level}', period_start, 'UTC'), slot_id, park_id, zone_id, vehicle_type,
                   sum(occupied_seconds), sum(available_seconds), sum(transitions)
            FROM analytics.occupancy_{source}
            WHERE slot_id = ANY($1)
              AND period_start >= date_trunc('{level}', $2::timestamptz, 'UTC')
              AND period_start < (date_trunc('{level}', $3::timestamptz AT TIME ZONE 'UTC') + interval '1 {level}') AT TIME ZONE 'UTC'
            GROUP BY 1, 2, 3, 4, 5
            ON CONFLICT (period_start, slot_id, park_id, zone_id, vehicle_type)
            DO UPDATE SET occupied_seconds = EXCLUDED.occupied_seconds,
                          available_seconds = EXCLUDED.available_seconds,
                          transitions = EXCLUDED.transitions
            """,
            connection,
            transaction);
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, slotIds));
        command.Parameters.Add(Instant(first));
        command.Parameters.Add(Instant(last));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.UtcDateTime };

    private static NpgsqlParameter Array<T>(NpgsqlDbType type, T[] values) => new() { NpgsqlDbType = NpgsqlDbType.Array | type, Value = values };
}
