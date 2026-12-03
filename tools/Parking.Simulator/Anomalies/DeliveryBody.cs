using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Parking.Simulator.Anomalies;

/// <summary>
/// The request body of a delivery (spec section 8), with the instant moved by <c>shift</c> from the
/// plan's window to the run's. Events of the new sensor type carry <c>metadata</c>.
/// </summary>
internal static class DeliveryBody
{
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    public static string Write(Delivery delivery, TimeSpan shift)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var simulated = delivery.Event;

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("eventId", simulated.EventId.ToString("D"));
            writer.WriteString("sensorId", simulated.SensorId.ToString("D"));
            if (delivery.Invalid != InvalidKind.MissingField)
            {
                writer.WriteString("slotId", simulated.SlotId.ToString("D"));
            }

            writer.WriteString("type", delivery.Invalid == InvalidKind.InvalidType ? "busy" : simulated.Type);
            writer.WriteString("occurredAt", (simulated.OccurredAt + shift).UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture));
            writer.WriteString("sensorType", simulated.SensorType);
            if (simulated.SensorType == LoadStream.NewSensorType)
            {
                // Derived from the id, so a body depends on the plan only.
                writer.WriteStartObject("metadata");
                writer.WriteNumber("co2Ppm", 400 + (simulated.EventId.ToByteArray()[15] % 200));
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        var body = Encoding.UTF8.GetString(stream.ToArray());
        return delivery.Invalid == InvalidKind.MalformedJson ? body[..^1] : body;
    }

    /// <summary>The <c>code</c> the API records for each kind (spec section 8; F3-D1).</summary>
    public static string ExpectedCode(InvalidKind kind) => kind switch
    {
        InvalidKind.UnknownSlot => "ingestion.unknown-slot",
        InvalidKind.SensorNotActive => "ingestion.sensor-not-active",
        _ => "validation-failed",
    };
}
