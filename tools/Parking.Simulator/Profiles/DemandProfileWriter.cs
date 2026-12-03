using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parking.Simulator.Profiles;

/// <summary>The profiles as JSON, to be kept and hashed with the seed.</summary>
internal static class DemandProfileWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ToJson(DemandProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return JsonSerializer.Serialize(profile, Json) + "\n";
    }
}
