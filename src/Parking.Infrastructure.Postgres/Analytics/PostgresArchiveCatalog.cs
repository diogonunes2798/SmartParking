using Npgsql;
using NpgsqlTypes;
using Parking.Application.Lifecycle;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary><c>analytics.archive_batches</c>, the manifests of the archive (F4-LIFE), with explicit SQL.</summary>
internal sealed class PostgresArchiveCatalog(NpgsqlDataSource dataSource, TimeProvider clock) : IArchiveCatalog
{
    public async Task AddAsync(ArchiveBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO analytics.archive_batches (id, state, file_name, document_count, sha256, boundary, created_at, updated_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $7)
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = batch.Id });
        command.Parameters.Add(new NpgsqlParameter { Value = batch.State.ToString() });
        command.Parameters.Add(new NpgsqlParameter { Value = batch.File.FileName });
        command.Parameters.Add(new NpgsqlParameter { Value = batch.File.Count });
        command.Parameters.Add(new NpgsqlParameter { Value = batch.File.Sha256 });
        command.Parameters.Add(Instant(batch.Boundary));
        command.Parameters.Add(Instant(clock.GetUtcNow()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetStateAsync(Guid batchId, ArchiveBatchState state, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("UPDATE analytics.archive_batches SET state = $2, updated_at = $3 WHERE id = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = batchId });
        command.Parameters.Add(new NpgsqlParameter { Value = state.ToString() });
        command.Parameters.Add(Instant(clock.GetUtcNow()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ArchiveBatch>> ListUnfinishedAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, state, file_name, document_count, sha256, boundary FROM analytics.archive_batches WHERE state IN ('Exported', 'Verified') ORDER BY created_at, id");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var batches = new List<ArchiveBatch>();
        while (await reader.ReadAsync(cancellationToken))
        {
            batches.Add(new ArchiveBatch(
                reader.GetGuid(0),
                Enum.Parse<ArchiveBatchState>(reader.GetString(1)),
                new ArchiveFile(reader.GetString(2), reader.GetInt32(3), reader.GetString(4)),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return batches;
    }

    private static NpgsqlParameter Instant(DateTimeOffset value) => new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = value.UtcDateTime };
}
