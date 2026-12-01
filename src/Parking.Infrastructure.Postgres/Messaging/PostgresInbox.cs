using Npgsql;
using NpgsqlTypes;
using Parking.Application.Messaging;

namespace Parking.Infrastructure.Postgres.Messaging;

/// <summary>
/// <c>messaging.inbox(consumer, message_id)</c> with explicit SQL over the data source, as the
/// consumers are singletons outside any request's DbContext. Recording is idempotent
/// (<c>ON CONFLICT DO NOTHING</c>): a redelivered message keeps its first row.
/// </summary>
internal sealed class PostgresInbox(NpgsqlDataSource dataSource, TimeProvider clock) : IInbox
{
    private const string InsertSql =
        """
        INSERT INTO messaging.inbox (consumer, message_id, processed_at)
        SELECT $1, id, $3 FROM unnest($2::uuid[]) AS ids(id)
        ON CONFLICT (consumer, message_id) DO NOTHING
        """;

    public async Task RecordAsync(string consumer, IReadOnlyCollection<Guid> messageIds, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        ArgumentNullException.ThrowIfNull(messageIds);
        if (messageIds.Count == 0)
        {
            return;
        }

        await using var command = dataSource.CreateCommand(InsertSql);
        command.Parameters.Add(new NpgsqlParameter { Value = consumer });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = messageIds.Distinct().ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = clock.GetUtcNow().UtcDateTime });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
