using System.Text.Json;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>JSON of outbox payloads and audit details: camelCase, by runtime type.</summary>
internal static class MessageJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);
}
