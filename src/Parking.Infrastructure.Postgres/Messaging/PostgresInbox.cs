using Npgsql;
using NpgsqlTypes;
using Parking.Application.Messaging;

namespace Parking.Infrastructure.Postgres.Messaging;

/// <summary>
/// <c>messaging.inbox(consumer, message_id)</c> with explicit SQL over the data source, as the
/// consumers are singletons outside any request's DbContext. Recording is idempotent: a redelivered
/// message keeps its row, whose stream position only moves forward (inbox retention, F4-LIFE).
/// </summary>
internal sealed class PostgresInbox(NpgsqlDataSource dataSource, TimeProvider clock) : IInbox
{
    /// <summary>
    /// Rows are written in message order, so concurrent writers lock them in the same order.
    /// <c>old.message_id IS NULL</c> (PostgreSQL 18 RETURNING OLD) is true for the rows inserted now.
    /// </summary>
    internal const string RecordSql =
        """
        INSERT INTO messaging.inbox AS i (consumer, message_id, processed_at, stream_ms)
        SELECT $1, id, $3, max(ms) FROM unnest($2::uuid[], $4::bigint[]) AS receipts(id, ms)
        GROUP BY id
        ORDER BY id
        ON CONFLICT (consumer, message_id) DO UPDATE SET stream_ms = GREATEST(i.stream_ms, EXCLUDED.stream_ms)
        RETURNING message_id, old.message_id IS NULL
        """;

    public async Task RecordAsync(string consumer, IReadOnlyCollection<InboxReceipt> receipts, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        ArgumentNullException.ThrowIfNull(receipts);
        if (receipts.Count == 0)
        {
            return;
        }

        await using var command = dataSource.CreateCommand(RecordSql);
        AddParameters(command, consumer, [.. receipts.Select(r => r.MessageId)], clock.GetUtcNow(), [.. receipts.Select(r => r.StreamMs)]);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static void AddParameters(NpgsqlCommand command, string consumer, Guid[] ids, DateTimeOffset now, long[] streamMs)
    {
        command.Parameters.Add(new NpgsqlParameter { Value = consumer });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = ids });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = now.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint, Value = streamMs });
    }
}
