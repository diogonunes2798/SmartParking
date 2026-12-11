using Npgsql;

namespace Parking.IntegrationTests.Analytics;

/// <summary>H and V-PG: schema analytics of PostgreSQL.</summary>
internal sealed class PostgresAnalyticsProbe(NpgsqlDataSource dataSource) : IAnalyticsProbe
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<List<(DateTimeOffset Period, decimal Occupied, decimal Available, int Transitions)>> RowsAsync(string level, Guid slotId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = dataSource.CreateCommand(
            $"SELECT period_start, occupied_seconds, available_seconds, transitions FROM analytics.occupancy_{level} WHERE slot_id = $1 ORDER BY period_start");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<(DateTimeOffset, decimal, decimal, int)>();
        while (await reader.ReadAsync(ct))
        {
            rows.Add((reader.GetFieldValue<DateTimeOffset>(0).ToUniversalTime(), reader.GetDecimal(1), reader.GetDecimal(2), reader.GetInt32(3)));
        }

        return rows;
    }

    public async Task<List<decimal>> RatesAsync(string level, Guid slotId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = dataSource.CreateCommand(
            $"SELECT round(rate, 6) FROM analytics.occupancy_{level} WHERE slot_id = $1 ORDER BY period_start");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rates = new List<decimal>();
        while (await reader.ReadAsync(ct))
        {
            rates.Add(reader.GetDecimal(0));
        }

        return rates;
    }

    public async Task<List<string>> DumpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var dump = new List<string>();
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            await using var command = dataSource.CreateCommand(
                $"SELECT t::text FROM analytics.occupancy_{level} AS t ORDER BY period_start, slot_id");
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                dump.Add($"{level} {reader.GetString(0)}");
            }
        }

        return dump;
    }

    public async Task<(Guid ParkId, Guid ZoneId, string VehicleType)> DimensionsAsync(string level, Guid slotId)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = dataSource.CreateCommand(
            $"SELECT DISTINCT park_id, zone_id, vehicle_type FROM analytics.occupancy_{level} WHERE slot_id = $1");
        command.Parameters.AddWithValue(slotId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        Assert.True(await reader.ReadAsync(ct));
        var dimensions = (reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2));
        Assert.False(await reader.ReadAsync(ct), "more than one set of dimensions");
        return dimensions;
    }

    public async Task<List<(Guid Id, string State, string File, int Count, string Sha256)>> BatchesAsync()
    {
        await using var command = dataSource.CreateCommand("SELECT id, state, file_name, document_count, sha256 FROM analytics.archive_batches ORDER BY id");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var batches = new List<(Guid, string, string, int, string)>();
        while (await reader.ReadAsync(Ct))
        {
            batches.Add((reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4)));
        }

        return batches;
    }

    public async Task<DateTimeOffset?> ArchivedBeforeAsync()
    {
        await using var command = dataSource.CreateCommand("SELECT archived_before FROM analytics.aggregation_state");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        return await reader.ReadAsync(Ct) && !reader.IsDBNull(0)
            ? reader.GetFieldValue<DateTimeOffset>(0)
            : null;
    }

    public Task MoveSlotAsync(Guid slotId, Guid parkId, string vehicleType) =>
        ExecuteAsync("UPDATE core.slots SET park_id = $1, vehicle_type = $2 WHERE id = $3", parkId, vehicleType, slotId);

    public Task SetAggregatedUntilAsync(DateTimeOffset instant) =>
        ExecuteAsync("UPDATE analytics.aggregation_state SET aggregated_until = $1", instant);

    public Task SetArchivedBeforeAsync(DateTimeOffset instant) =>
        ExecuteAsync("UPDATE analytics.aggregation_state SET archived_before = $1", instant);

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = dataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter);
        }

        await command.ExecuteNonQueryAsync(Ct);
    }
}
