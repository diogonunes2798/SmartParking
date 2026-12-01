using Npgsql;
using NpgsqlTypes;
using Parking.Application.Messaging;

namespace Parking.Infrastructure.Postgres.Messaging;

/// <summary>
/// The reconciler's reads and deletes (spec section 7.2, step 4) with explicit SQL. A message is
/// undelivered when some consumer of the set has no inbox row for it. The outbox is small once it is
/// cleaned, so the scans need no index of their own; paging is keyset on (published_at, id).
/// </summary>
internal sealed class PostgresOutboxReconciliationStore(NpgsqlDataSource dataSource) : IOutboxReconciliationStore
{
    private const string ListSql =
        """
        SELECT o.id, o.type, o.payload::text, o.occurred_at, o.attempts, o.published_at
        FROM messaging.outbox o
        WHERE o.published_at IS NOT NULL
          AND o.published_at < $1
          AND ($2::timestamptz IS NULL OR (o.published_at, o.id) > ($2::timestamptz, $3::uuid))
          AND EXISTS (
            SELECT 1 FROM unnest($4::text[]) AS c(name)
            WHERE NOT EXISTS (SELECT 1 FROM messaging.inbox i WHERE i.consumer = c.name AND i.message_id = o.id))
        ORDER BY o.published_at, o.id
        LIMIT $5
        """;

    private const string DeleteSql =
        """
        DELETE FROM messaging.outbox
        WHERE id IN (
          SELECT o.id FROM messaging.outbox o
          WHERE o.published_at IS NOT NULL
            AND NOT EXISTS (
              SELECT 1 FROM unnest($1::text[]) AS c(name)
              WHERE NOT EXISTS (SELECT 1 FROM messaging.inbox i WHERE i.consumer = c.name AND i.message_id = o.id))
          ORDER BY o.published_at, o.id
          LIMIT $2)
        """;

    public async Task<IReadOnlyList<PublishedOutboxMessage>> ListUndeliveredAsync(
        DateTimeOffset publishedBefore,
        (DateTimeOffset PublishedAt, Guid Id)? after,
        IReadOnlyCollection<string> consumers,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(consumers);

        await using var command = dataSource.CreateCommand(ListSql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = publishedBefore.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = after is { } a ? a.PublishedAt.UtcDateTime : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = after is { } b ? b.Id : DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = consumers.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { Value = limit });

        var messages = new List<PublishedOutboxMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var envelope = new OutboxEnvelope(
                reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetInt32(4));
            messages.Add(new PublishedOutboxMessage(envelope, reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return messages;
    }

    public async Task<int> DeleteDeliveredAsync(IReadOnlyCollection<string> consumers, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(consumers);

        await using var command = dataSource.CreateCommand(DeleteSql);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = consumers.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { Value = limit });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
