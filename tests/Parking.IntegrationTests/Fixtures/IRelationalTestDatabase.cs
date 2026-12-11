using System.Text.Json;
using Npgsql;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>H and V-PG: the shared tables of PostgreSQL, read as the owner.</summary>
public interface IRelationalTestDatabase : ITestDatabase
{
    NpgsqlDataSource DataSource { get; }

    async Task<List<string>> ITestDatabase.AuditActionsAsync(Guid entityId, CancellationToken ct) =>
        await ColumnAsync(
            "SELECT action || ':' || entity_type || ':' || (actor_id IS NOT NULL) FROM audit.entries WHERE entity_id = $1 ORDER BY occurred_at, (data->>'version')::bigint NULLS FIRST, id",
            ct, entityId);

    async Task<long> ITestDatabase.AuditCountAsync(Guid entityId, string action, CancellationToken ct) =>
        (long)(await ScalarAsync("SELECT count(*) FROM audit.entries WHERE entity_id = $1 AND action = $2", ct, entityId, action))!;

    async Task<List<string>> ITestDatabase.OutboxTypesAsync(Guid sessionId, CancellationToken ct) =>
        await ColumnAsync("SELECT type FROM messaging.outbox WHERE payload->>'sessionId' = $1 ORDER BY occurred_at, type", ct, sessionId.ToString());

    async Task<JsonElement> ITestDatabase.OutboxPayloadAsync(Guid sessionId, string type, CancellationToken ct)
    {
        var payload = Assert.IsType<string>(await ScalarAsync(
            "SELECT payload::text FROM messaging.outbox WHERE payload->>'sessionId' = $1 AND type = $2", ct, sessionId.ToString(), type));
        return JsonDocument.Parse(payload).RootElement.Clone();
    }

    async Task<List<(string Type, JsonElement Payload)>> ITestDatabase.OutboxForAsync(string idProperty, Guid entityId, CancellationToken ct)
    {
        // The property name comes from the tests, never from input.
        await using var command = DataSource.CreateCommand(
            $"SELECT type, payload::text FROM messaging.outbox WHERE payload->>'{idProperty}' = $1 ORDER BY occurred_at, (payload->>'version')::bigint");
        command.Parameters.AddWithValue(entityId.ToString());
        await using var reader = await command.ExecuteReaderAsync(ct);

        var messages = new List<(string, JsonElement)>();
        while (await reader.ReadAsync(ct))
        {
            messages.Add((reader.GetString(0), JsonDocument.Parse(reader.GetString(1)).RootElement.Clone()));
        }

        return messages;
    }

    async Task<long> ITestDatabase.OutboxRowsAsync(CancellationToken ct) =>
        (long)(await ScalarAsync("SELECT count(*) FROM messaging.outbox", ct))!;

    async Task<long> ITestDatabase.PaymentsAsync(Guid sessionId, CancellationToken ct) =>
        (long)(await ScalarAsync("SELECT count(*) FROM core.payments WHERE session_id = $1", ct, sessionId))!;

    async Task<long> ITestDatabase.RevenuePaymentsAsync(Guid slotId, CancellationToken ct) =>
        (long)(await ScalarAsync("SELECT coalesce(sum(payments), 0)::bigint FROM analytics.revenue_month WHERE slot_id = $1", ct, slotId))!;

    async Task<string?> ITestDatabase.RevenueOfAsync(Guid slotId, CancellationToken ct) =>
        await ScalarAsync(
            "SELECT park_id || '|' || zone_id || '|' || vehicle_type || '|' || amount FROM analytics.revenue_month WHERE slot_id = $1", ct, slotId) as string;

    async Task<string?> ITestDatabase.SessionTokenAsync(Guid sessionId, CancellationToken ct) =>
        await ScalarAsync("SELECT xmin::text FROM core.sessions WHERE id = $1", ct, sessionId) as string;

    async Task<string?> ITestDatabase.SessionStateAsync(Guid sessionId, CancellationToken ct) =>
        await ScalarAsync(
            "SELECT status || '|' || coalesce(ended_at::text, '') || '|' || coalesce(amount::text, '') FROM core.sessions WHERE id = $1", ct, sessionId) as string;

    async Task ITestDatabase.SeedOccupancyAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType,
        decimal occupied, decimal available, int transitions, CancellationToken ct) =>
        await ScalarAsync(
            $"INSERT INTO analytics.occupancy_{level} (period_start, slot_id, park_id, zone_id, vehicle_type, occupied_seconds, available_seconds, transitions) VALUES ($1, $2, $3, $4, $5, $6, $7, $8)",
            ct, period.UtcDateTime, slot, park, zone, vehicleType, occupied, available, transitions);

    async Task ITestDatabase.SeedRevenueAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType,
        decimal amount, long payments, CancellationToken ct) =>
        await ScalarAsync(
            $"INSERT INTO analytics.revenue_{level} (period_start, slot_id, park_id, zone_id, vehicle_type, amount, payments) VALUES ($1, $2, $3, $4, $5, $6, $7)",
            ct, period.UtcDateTime, slot, park, zone, vehicleType, amount, payments);

    async Task ITestDatabase.SeedAggregationStateAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        await ScalarAsync(
            """
            INSERT INTO analytics.aggregation_state (id, aggregated_from, aggregated_until, received_watermark) VALUES (1, $1, $2, $2)
            ON CONFLICT (id) DO UPDATE SET aggregated_from = $1, aggregated_until = $2, received_watermark = $2
            """,
            ct, from.UtcDateTime, until.UtcDateTime);

    private async Task<object?> ScalarAsync(string sql, CancellationToken ct, params object[] parameters)
    {
        await using var command = DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter);
        }

        return await command.ExecuteScalarAsync(ct);
    }

    private async Task<List<string>> ColumnAsync(string sql, CancellationToken ct, params object[] parameters)
    {
        await using var command = DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync(ct);
        var values = new List<string>();
        while (await reader.ReadAsync(ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}
