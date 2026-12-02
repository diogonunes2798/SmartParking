using Npgsql;
using NpgsqlTypes;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary>
/// The reports with explicit SQL over the summary table of the requested level. Table and column
/// names come from the enumerations below, never from input; the instants are parameters. The primary
/// keys start with <c>period_start</c>, which is the range filtered.
/// </summary>
internal sealed class PostgresAnalyticsReports(NpgsqlDataSource dataSource) : IAnalyticsReports
{
    public async Task<IReadOnlyList<OccupancyReportRow>> OccupancyAsync(ReportQuery query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var command = Command(
            $"""
            SELECT period_start, {Column(query.GroupBy)}::text, sum(occupied_seconds), sum(available_seconds),
                   round(sum(occupied_seconds) / NULLIF(sum(available_seconds), 0), 6), sum(transitions)::bigint
            FROM analytics.occupancy_{Level(query.Granularity)}
            WHERE period_start >= $1 AND period_start < $2
            GROUP BY 1, 2
            ORDER BY 1, 2
            LIMIT $3
            """,
            query,
            limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<OccupancyReportRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new OccupancyReportRow(
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetString(1),
                reader.GetDecimal(2),
                reader.GetDecimal(3),
                reader.IsDBNull(4) ? null : reader.GetDecimal(4),
                reader.GetInt64(5)));
        }

        return rows;
    }

    public async Task<IReadOnlyList<RevenueReportRow>> RevenueAsync(ReportQuery query, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var command = Command(
            $"""
            SELECT period_start, {Column(query.GroupBy)}::text, sum(amount), sum(payments)::bigint
            FROM analytics.revenue_{Level(query.Granularity)}
            WHERE period_start >= $1 AND period_start < $2
            GROUP BY 1, 2
            ORDER BY 1, 2
            LIMIT $3
            """,
            query,
            limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<RevenueReportRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new RevenueReportRow(reader.GetFieldValue<DateTimeOffset>(0), reader.GetString(1), reader.GetDecimal(2), reader.GetInt64(3)));
        }

        return rows;
    }

    public async Task<DateTimeOffset?> OccupancyComputedUntilAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT aggregated_until FROM analytics.aggregation_state");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? reader.GetFieldValue<DateTimeOffset>(0) : null;
    }

    private NpgsqlCommand Command(string sql, ReportQuery query, int limit)
    {
        var command = dataSource.CreateCommand(sql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = query.From.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = query.To.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { Value = limit });
        return command;
    }

    private static string Level(ReportGranularity granularity) => granularity switch
    {
        ReportGranularity.Hour => "hour",
        ReportGranularity.Day => "day",
        ReportGranularity.Week => "week",
        ReportGranularity.Month => "month",
        _ => throw new ArgumentOutOfRangeException(nameof(granularity)),
    };

    private static string Column(ReportGroupBy groupBy) => groupBy switch
    {
        ReportGroupBy.Slot => "slot_id",
        ReportGroupBy.Park => "park_id",
        ReportGroupBy.Zone => "zone_id",
        ReportGroupBy.VehicleType => "vehicle_type",
        _ => throw new ArgumentOutOfRangeException(nameof(groupBy)),
    };
}
