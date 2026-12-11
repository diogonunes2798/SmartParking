using System.Text;
using Npgsql;

namespace Parking.IntegrationTests.Security;

/// <summary>H and V-PG: every table of PostgreSQL that could hold a user's data.</summary>
internal sealed class PostgresPersonalDataProbe(NpgsqlDataSource dataSource) : IPersonalDataProbe
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async Task<long> PlatesOfAsync(Guid userId)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT count(*) FROM core.vehicles WHERE user_id = $1 AND (encrypted_plate IS NOT NULL OR plate_index IS NOT NULL)");
        command.Parameters.AddWithValue(userId);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    public async Task<(string? Name, string? Email)> UserRowAsync(Guid id) =>
        await RowAsync("SELECT encrypted_name, encrypted_email FROM core.users WHERE id = $1", id);

    public async Task<(string? Plate, string? Index)> VehicleRowAsync(Guid id) =>
        await RowAsync("SELECT encrypted_plate, plate_index FROM core.vehicles WHERE id = $1", id);

    public async Task<IReadOnlyList<string>> UserMessageReceiptsAsync()
    {
        await using var command = dataSource.CreateCommand(
            "SELECT o.type || ':' || count(i.consumer) FROM messaging.outbox o LEFT JOIN messaging.inbox i ON i.message_id = o.id WHERE o.type LIKE 'users.%' OR o.type LIKE 'vehicles.%' GROUP BY o.id, o.type ORDER BY o.type");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var receipts = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            receipts.Add(reader.GetString(0));
        }

        return receipts;
    }

    public async Task<string> FinancialRecordsAsync() =>
        await TableAsync("core.sessions") + await TableAsync("core.payments");

    public async Task<string> DumpAsync()
    {
        var tables = new List<string>();
        await using (var command = dataSource.CreateCommand(
            "SELECT table_schema || '.' || table_name FROM information_schema.tables WHERE table_schema IN ('core', 'audit', 'messaging', 'analytics', 'ingest') AND table_type = 'BASE TABLE' ORDER BY 1"))
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var relational = new StringBuilder();
        foreach (var table in tables)
        {
            relational.AppendLine(await TableAsync(table));
        }

        return relational.ToString();
    }

    private async Task<string> TableAsync(string table)
    {
        // Names come from the catalogue or from this file, never from input.
        await using var command = dataSource.CreateCommand($"SELECT coalesce(string_agg(row_to_json(t)::text, E'\\n' ORDER BY row_to_json(t)::text), '') FROM {table} t");
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    private async Task<(string?, string?)> RowAsync(string sql, Guid id)
    {
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue(id);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct));
        return (reader.IsDBNull(0) ? null : reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }
}
