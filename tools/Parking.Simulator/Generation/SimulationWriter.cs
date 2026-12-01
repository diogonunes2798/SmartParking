using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Parking.Simulator.Generation;

/// <summary>
/// Writes deliveries as NDJSON in the API body format and the expected state as JSON. Fields,
/// order and formats are fixed here (not by serializer defaults), because the output is hashed.
/// </summary>
internal static class SimulationWriter
{
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public static string ToNdjson(IEnumerable<SimulatedEvent> deliveries)
    {
        ArgumentNullException.ThrowIfNull(deliveries);

        var builder = new StringBuilder();
        foreach (var delivered in deliveries)
        {
            builder.Append(Write(writer =>
            {
                writer.WriteStartObject();
                writer.WriteString("eventId", delivered.EventId.ToString("D"));
                writer.WriteString("sensorId", delivered.SensorId.ToString("D"));
                writer.WriteString("slotId", delivered.SlotId.ToString("D"));
                writer.WriteString("type", delivered.Type);
                writer.WriteString("occurredAt", Format(delivered.OccurredAt));
                writer.WriteString("sensorType", delivered.SensorType);
                writer.WriteEndObject();
            }));
            builder.Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>The expected state, one entry per slot, ordered by slot id.</summary>
    public static string ToJson(IReadOnlyDictionary<Guid, ExpectedSlotState> expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

        return Write(writer =>
        {
            writer.WriteStartArray();
            foreach (var state in expected.Values.OrderBy(s => s.SlotId.ToString("D"), StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("slotId", state.SlotId.ToString("D"));
                writer.WriteString("state", state.State);
                if (state.EventId is { } eventId)
                {
                    writer.WriteString("eventId", eventId.ToString("D"));
                }
                else
                {
                    writer.WriteNull("eventId");
                }

                if (state.OccurredAt is { } occurredAt)
                {
                    writer.WriteString("occurredAt", Format(occurredAt));
                }
                else
                {
                    writer.WriteNull("occurredAt");
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }) + "\n";
    }

    /// <summary>Lowercase hexadecimal SHA-256 of the UTF-8 text.</summary>
    public static string Sha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string Format(DateTimeOffset instant) =>
        instant.UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture);

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
