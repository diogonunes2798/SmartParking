using System.Text;
using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>Variant V-PG: the tables of schema ingest, where the state of a slot is written with its event.</summary>
internal sealed class PostgresIngestionLog(IRelationalTestDatabase database) : IIngestionLog
{
    public async Task<LoggedEvent?> FindAsync(Guid eventId, CancellationToken ct)
    {
        await using var command = database.DataSource.CreateCommand(
            """
            SELECT sensor_id, slot_id, park_id, zone_id, type, occurred_at, received_at, sensor_type, metadata::text
            FROM ingest.occupancy_events WHERE event_id = $1
            """);
        command.Parameters.AddWithValue(eventId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new LoggedEvent(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetGuid(2),
                reader.GetGuid(3),
                reader.GetString(4),
                reader.GetDateTime(5),
                reader.GetDateTime(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8))
            : null;
    }

    public Task<long> CountAsync(Guid eventId, CancellationToken ct) =>
        ScalarAsync("SELECT count(*) FROM ingest.occupancy_events WHERE event_id = $1", eventId, ct);

    public async Task<IReadOnlyList<LoggedRejection>> RejectionsAsync(string bodyStart, CancellationToken ct)
    {
        // The body is kept as bytes, so it is matched as bytes.
        await using var command = database.DataSource.CreateCommand(
            """
            SELECT code, errors::text, body, body_length, truncated, received_at
            FROM ingest.rejected_events WHERE substring(body FROM 1 FOR octet_length($1)) = $1
            """);
        command.Parameters.AddWithValue(Encoding.UTF8.GetBytes(bodyStart));
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rejections = new List<LoggedRejection>();
        while (await reader.ReadAsync(ct))
        {
            using var errors = JsonDocument.Parse(reader.GetString(1));
            rejections.Add(new LoggedRejection(
                reader.GetString(0),
                errors.RootElement.ValueKind == JsonValueKind.Object ? [.. errors.RootElement.EnumerateObject().Select(e => e.Name)] : [],
                Encoding.UTF8.GetString(reader.GetFieldValue<byte[]>(2)),
                reader.GetInt64(3),
                reader.GetBoolean(4),
                reader.GetDateTime(5) != default));
        }

        return rejections;
    }

    public async Task<bool> TouchedStateAsync(Guid eventId, Guid slotId, CancellationToken ct) =>
        await ScalarAsync("SELECT count(*) FROM ingest.slot_state WHERE slot_id = $1", slotId, ct) > 0;

    private async Task<long> ScalarAsync(string sql, Guid id, CancellationToken ct)
    {
        await using var command = database.DataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(id);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }
}
