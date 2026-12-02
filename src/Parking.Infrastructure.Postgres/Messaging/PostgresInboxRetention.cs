using Npgsql;
using Parking.Application.Messaging;

namespace Parking.Infrastructure.Postgres.Messaging;

/// <summary>
/// Deletes whole messages from the inbox (every consumer's row together), only once the outbox row is
/// gone and every row's stream position is known and old enough (F4-LIFE).
/// </summary>
internal sealed class PostgresInboxRetention(NpgsqlDataSource dataSource) : IInboxRetention
{
    private const string DeleteSql =
        """
        DELETE FROM messaging.inbox
        WHERE message_id IN (
          SELECT i.message_id FROM messaging.inbox i
          WHERE NOT EXISTS (SELECT 1 FROM messaging.outbox o WHERE o.id = i.message_id)
          GROUP BY i.message_id
          HAVING bool_and(i.stream_ms IS NOT NULL AND i.stream_ms < $1)
          LIMIT $2)
        """;

    public async Task<int> DeleteSettledAsync(long beforeStreamMs, int limit, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(DeleteSql);
        command.Parameters.Add(new NpgsqlParameter { Value = beforeStreamMs });
        command.Parameters.Add(new NpgsqlParameter { Value = limit });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
