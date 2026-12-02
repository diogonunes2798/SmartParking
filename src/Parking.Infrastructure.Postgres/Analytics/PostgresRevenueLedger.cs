using Npgsql;
using NpgsqlTypes;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary>
/// <c>analytics.revenue_{hour,day,week,month}</c> with explicit SQL over the data source (F4-AGG).
/// One transaction inserts the inbox rows with <c>ON CONFLICT DO NOTHING RETURNING</c> and adds only
/// the entries whose row was inserted now, so a redelivery, or the same message on two instances,
/// adds nothing: the second insert waits for the first transaction and then returns no row. Every
/// level is incremented (never recomputed from the hours), which stays correct when instances commit
/// concurrently; rows are locked in key order. Buckets are cut in UTC whatever the session's time
/// zone (<c>date_trunc</c> with an explicit zone, Q13).
/// </summary>
internal sealed class PostgresRevenueLedger(NpgsqlDataSource dataSource, TimeProvider clock) : IRevenueLedger
{
    private static readonly string[] Levels = ["hour", "day", "week", "month"];

    private const string InboxSql =
        """
        INSERT INTO messaging.inbox (consumer, message_id, processed_at)
        SELECT $1, id, $3 FROM unnest($2::uuid[]) AS ids(id)
        ORDER BY id
        ON CONFLICT (consumer, message_id) DO NOTHING
        RETURNING message_id
        """;

    public async Task ApplyAsync(string consumer, IReadOnlyCollection<RevenueMessage> messages, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumer);
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0)
        {
            return;
        }

        var byId = messages.DistinctBy(message => message.MessageId).ToDictionary(message => message.MessageId);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var added = new List<RevenueEntry>();
        await using (var inbox = new NpgsqlCommand(InboxSql, connection, transaction))
        {
            inbox.Parameters.Add(new NpgsqlParameter { Value = consumer });
            inbox.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid, Value = byId.Keys.ToArray() });
            inbox.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = clock.GetUtcNow().UtcDateTime });
            await using var reader = await inbox.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (byId[reader.GetGuid(0)].Revenue is { } entry)
                {
                    added.Add(entry);
                }
            }
        }

        if (added.Count > 0)
        {
            foreach (var level in Levels)
            {
                await AddAsync(connection, transaction, level, added, cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task AddAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string level, List<RevenueEntry> entries, CancellationToken cancellationToken)
    {
        // level is one of the constants above, never input.
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO analytics.revenue_{level} AS t (period_start, slot_id, park_id, zone_id, vehicle_type, amount, payments)
            SELECT date_trunc('{level}', e.paid_at, 'UTC'), e.slot_id, e.park_id, e.zone_id, e.vehicle_type, sum(e.amount), count(*)
            FROM unnest($1::uuid[], $2::uuid[], $3::uuid[], $4::text[], $5::timestamptz[], $6::numeric[])
                AS e(slot_id, park_id, zone_id, vehicle_type, paid_at, amount)
            GROUP BY 1, 2, 3, 4, 5
            ORDER BY 1, 2, 3, 4, 5
            ON CONFLICT (period_start, slot_id, park_id, zone_id, vehicle_type)
            DO UPDATE SET amount = t.amount + EXCLUDED.amount, payments = t.payments + EXCLUDED.payments
            """,
            connection,
            transaction);
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, entries.Select(e => e.SlotId).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, entries.Select(e => e.ParkId).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Uuid, entries.Select(e => e.ZoneId).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Text, entries.Select(e => e.VehicleType.ToString()).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.TimestampTz, entries.Select(e => e.PaidAt.UtcDateTime).ToArray()));
        command.Parameters.Add(Array(NpgsqlDbType.Numeric, entries.Select(e => e.Amount).ToArray()));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static NpgsqlParameter Array<T>(NpgsqlDbType type, T[] values) => new() { NpgsqlDbType = NpgsqlDbType.Array | type, Value = values };
}
