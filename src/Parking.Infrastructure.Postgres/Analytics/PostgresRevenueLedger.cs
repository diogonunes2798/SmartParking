using Npgsql;
using NpgsqlTypes;
using Parking.Application.Analytics;
using Parking.Infrastructure.Postgres.Messaging;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary>
/// <c>analytics.revenue_{hour,day,week,month}</c> with explicit SQL over the data source (F4-AGG).
/// One transaction records the inbox rows (<see cref="PostgresInbox.RecordSql"/>) and adds only
/// the entries whose row was inserted now, so a redelivery, or the same message on two instances,
/// adds nothing: the second insert waits for the first transaction and then returns no row. Every
/// level is incremented (never recomputed from the hours), which stays correct when instances commit
/// concurrently; rows are locked in key order. Buckets are cut in UTC whatever the session's time
/// zone (<c>date_trunc</c> with an explicit zone, Q13).
/// </summary>
internal sealed class PostgresRevenueLedger(NpgsqlDataSource dataSource, TimeProvider clock) : IRevenueLedger
{
    private static readonly string[] Levels = ["hour", "day", "week", "month"];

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
        await using (var inbox = new NpgsqlCommand(PostgresInbox.RecordSql, connection, transaction))
        {
            PostgresInbox.AddParameters(
                inbox, consumer, [.. messages.Select(m => m.MessageId)], clock.GetUtcNow(), [.. messages.Select(m => m.StreamMs)]);
            await using var reader = await inbox.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                // Only a row inserted now adds revenue; one that existed just had its position moved.
                if (reader.GetBoolean(1) && byId[reader.GetGuid(0)].Revenue is { } entry)
                {
                    added.Add(entry);
                }
            }
        }

        if (added.Count > 0)
        {
            await AddAsync(connection, transaction, added, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Adds the entries to every period level, in the caller's transaction (V-PG applies them in the command's).</summary>
    internal static async Task AddAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, IReadOnlyList<RevenueEntry> entries, CancellationToken cancellationToken)
    {
        foreach (var level in Levels)
        {
            await AddAsync(connection, transaction, level, entries, cancellationToken);
        }
    }

    private static async Task AddAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, string level, IReadOnlyList<RevenueEntry> entries, CancellationToken cancellationToken)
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
