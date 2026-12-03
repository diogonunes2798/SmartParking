using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Parking.Simulator.Profiles;

/// <summary>
/// The profiles as JSON, to be kept and hashed with the seed. Fields, order and formats are fixed
/// here (not by serializer defaults), as in <see cref="Generation.SimulationWriter"/>.
/// </summary>
internal static class DemandProfileWriter
{
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static string ToJson(DemandProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("seed", profile.Seed);
            writer.WriteString("start", Format(profile.Start));
            writer.WriteNumber("days", profile.Days);
            writer.WriteStartArray("zones");
            foreach (var zone in profile.Zones)
            {
                writer.WriteStartObject();
                writer.WriteNumber("zone", zone.Zone);
                writer.WriteString("kind", zone.Kind.ToString());
                WriteCurve(writer, "weekday", zone.Weekday);
                WriteCurve(writer, "saturday", zone.Saturday);
                WriteCurve(writer, "sunday", zone.Sunday);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("largeEvents");
            foreach (var large in profile.LargeEvents)
            {
                writer.WriteStartObject();
                writer.WriteNumber("zone", large.Zone);
                writer.WriteString("start", Format(large.Start));
                writer.WriteString("end", Format(large.End));
                writer.WriteNumber("occupancyPerMille", large.OccupancyPerMille);
                writer.WriteNumber("afterPerMille", large.AfterPerMille);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteCurve(Utf8JsonWriter writer, string name, IReadOnlyList<int> curve)
    {
        writer.WriteStartArray(name);
        foreach (var value in curve)
        {
            writer.WriteNumberValue(value);
        }

        writer.WriteEndArray();
    }

    private static string Format(DateTimeOffset instant) => instant.UtcDateTime.ToString(InstantFormat, CultureInfo.InvariantCulture);
}
