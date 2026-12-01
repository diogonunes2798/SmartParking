using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>JSON of outbox payloads and audit details: camelCase, enums as names, by runtime type.</summary>
internal static class MessageJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);
}
