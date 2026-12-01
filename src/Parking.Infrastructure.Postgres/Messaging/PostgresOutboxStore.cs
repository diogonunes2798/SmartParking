using Npgsql;
using Parking.Application.Messaging;

namespace Parking.Infrastructure.Postgres.Messaging;

/// <summary>
/// Leases outbox rows with <c>FOR UPDATE SKIP LOCKED</c> in a transaction of its own, outside the
/// request's DbContext (messaging.md). The scan uses the partial index ix_outbox_unpublished.
/// </summary>
internal sealed class PostgresOutboxStore(NpgsqlDataSource dataSource) : IOutboxStore
{
    private const string LeaseSql =
        """
        SELECT id, type, payload::text, occurred_at, attempts
        FROM messaging.outbox
        WHERE published_at IS NULL
        ORDER BY occurred_at, id
        LIMIT $1
        FOR UPDATE SKIP LOCKED
        """;

    public async Task<IOutboxLease> LeaseAsync(int maxMessages, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessages);

        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var leased = false;
        try
        {
            var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var messages = new List<OutboxEnvelope>(maxMessages);
            await using (var command = new NpgsqlCommand(LeaseSql, connection, transaction) { Parameters = { new() { Value = maxMessages } } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    messages.Add(new OutboxEnvelope(
                        reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetInt32(4)));
                }
            }

            leased = true;
            return new PostgresOutboxLease(connection, transaction, messages);
        }
        finally
        {
            // The lease owns the connection (and its transaction) once it exists.
            if (!leased)
            {
                await connection.DisposeAsync();
            }
        }
    }
}
