using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Parking.Application.Lifecycle;

namespace Parking.Infrastructure.Postgres.Lifecycle;

/// <summary>
/// V-PG: the lifecycle's reads and its delete on ingest.occupancy_events (decision 45a). The selection is
/// H's (F4-D2): per slot, strictly older than the slot's latest instant before the boundary (the
/// anchor), on <c>ix_occupancy_events_slot_occurred</c>. There is no pending flag and nothing waits to
/// expire: a verified event is deleted at once, where H marks it for the TTL monitor. A line is the
/// event's columns as JSON, with instants in UTC to the millisecond, built here so that no server
/// setting changes the bytes.
/// </summary>
internal sealed class PostgresArchivableEvents(NpgsqlDataSource dataSource) : IArchivableEvents
{
    private const int SlotsPerQuery = 500;

    private const string SelectSql =
        """
        SELECT e.event_id, e.sensor_id, e.slot_id, e.park_id, e.zone_id, e.type, e.occurred_at, e.received_at, e.sensor_type, e.metadata::text
        FROM unnest($1::uuid[]) AS s(id)
        CROSS JOIN LATERAL (
            SELECT max(occurred_at) AS at FROM ingest.occupancy_events WHERE slot_id = s.id AND occurred_at < $2) anchor
        JOIN ingest.occupancy_events e ON e.slot_id = s.id AND e.occurred_at < anchor.at
        WHERE e.received_at < $3
        ORDER BY e.slot_id, e.occurred_at, e.event_id
        """;

    public async IAsyncEnumerable<IReadOnlyList<ArchivableEvent>> SelectAsync(
        IReadOnlyCollection<Guid> slotIds,
        DateTimeOffset occurredBefore,
        DateTimeOffset receivedBefore,
        int batchSize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var batch = new List<ArchivableEvent>(batchSize);
        foreach (var slots in slotIds.Chunk(SlotsPerQuery))
        {
            await using var command = dataSource.CreateCommand(SelectSql);
            command.Parameters.AddWithValue(slots);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, occurredBefore.UtcDateTime);
            command.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, receivedBefore.UtcDateTime);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                batch.Add(new ArchivableEvent(reader.GetGuid(0), await LineAsync(reader, cancellationToken)));
                if (batch.Count == batchSize)
                {
                    yield return batch;
                    batch = new List<ArchivableEvent>(batchSize);
                }
            }
        }

        if (batch.Count > 0)
        {
            yield return batch;
        }
    }

    public async Task<long> MarkExpiredAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventIds);
        if (eventIds.Count == 0)
        {
            return 0;
        }

        await using var command = dataSource.CreateCommand("DELETE FROM ingest.occupancy_events WHERE event_id = ANY($1)");
        command.Parameters.AddWithValue(eventIds.ToArray());
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<string> LineAsync(NpgsqlDataReader reader, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>();
        await using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("eventId", reader.GetGuid(0));
            json.WriteString("sensorId", reader.GetGuid(1));
            json.WriteString("slotId", reader.GetGuid(2));
            json.WriteString("parkId", reader.GetGuid(3));
            json.WriteString("zoneId", reader.GetGuid(4));
            json.WriteString("type", reader.GetString(5));
            json.WriteString("occurredAt", Instant(reader.GetFieldValue<DateTimeOffset>(6)));
            json.WriteString("receivedAt", Instant(reader.GetFieldValue<DateTimeOffset>(7)));
            if (!await reader.IsDBNullAsync(8, cancellationToken))
            {
                json.WriteString("sensorType", reader.GetString(8));
            }

            if (!await reader.IsDBNullAsync(9, cancellationToken))
            {
                // Rewritten without the sender's spacing: a line of the archive is one event.
                json.WritePropertyName("metadata");
                using var metadata = JsonDocument.Parse(reader.GetString(9));
                metadata.RootElement.WriteTo(json);
            }

            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string Instant(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
