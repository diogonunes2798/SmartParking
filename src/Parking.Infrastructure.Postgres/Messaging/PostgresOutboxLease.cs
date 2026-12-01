using Npgsql;
using Parking.Application.Messaging;

namespace Parking.Infrastructure.Postgres.Messaging;

/// <summary>
/// The locked rows of one pass. Marks are applied at commit in two set-based statements;
/// disposing without commit rolls back, so the rows return to the queue unchanged.
/// </summary>
internal sealed class PostgresOutboxLease(NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<OutboxEnvelope> messages)
    : IOutboxLease
{
    private readonly List<(Guid Id, DateTimeOffset At)> published = [];
    private readonly List<Guid> failed = [];

    public IReadOnlyList<OutboxEnvelope> Messages => messages;

    public void MarkPublished(Guid id, DateTimeOffset publishedAt) => published.Add((id, publishedAt));

    public void MarkFailed(Guid id) => failed.Add(id);

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (published.Count > 0)
        {
            await using var command = new NpgsqlCommand(
                """
                UPDATE messaging.outbox AS o SET published_at = p.published_at
                FROM unnest($1::uuid[], $2::timestamptz[]) AS p(id, published_at)
                WHERE o.id = p.id
                """,
                connection,
                transaction)
            {
                Parameters =
                {
                    new() { Value = published.Select(mark => mark.Id).ToArray() },
                    new() { Value = published.Select(mark => mark.At).ToArray() },
                },
            };
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (failed.Count > 0)
        {
            await using var command = new NpgsqlCommand(
                "UPDATE messaging.outbox SET attempts = attempts + 1 WHERE id = ANY($1)", connection, transaction)
            {
                Parameters = { new() { Value = failed.ToArray() } },
            };
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }
}
