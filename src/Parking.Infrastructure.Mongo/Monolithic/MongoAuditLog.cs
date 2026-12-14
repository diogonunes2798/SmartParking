using System.Text.Json;
using System.Text.Json.Serialization;
using MongoDB.Bson;
using Parking.Application.Auditing;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG: the entry joins the command's transaction. The application's role may insert and read, never change one.</summary>
internal sealed class MongoAuditLog(MongoCommandContext context) : IAuditLog
{
    // The same shape as the relational variants keep.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public void Record(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        context.Audit.Add(new BsonDocument
        {
            { "_id", MongoFilters.Uuid(Guid.CreateVersion7()) },
            { "occurredAt", record.OccurredAt.UtcDateTime },
            { "actorId", record.ActorId is { } actor ? MongoFilters.Uuid(actor) : BsonNull.Value },
            { "action", record.Action },
            { "entityType", record.EntityType },
            { "entityId", MongoFilters.Uuid(record.EntityId) },
            // Any JSON value: some details are a list.
            { "data", ToBson(JsonSerializer.SerializeToElement(record.Details, record.Details.GetType(), Options)) },
        });
    }

    // Not the driver's JSON reader: it turns decimal numbers into doubles, and jsonb keeps them exact.
    private static BsonValue ToBson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new BsonDocument(element.EnumerateObject().Select(p => new BsonElement(p.Name, ToBson(p.Value)))),
        JsonValueKind.Array => new BsonArray(element.EnumerateArray().Select(ToBson)),
        JsonValueKind.String => element.GetString()!,
        JsonValueKind.Number when element.TryGetInt32(out var small) => small,
        JsonValueKind.Number when element.TryGetInt64(out var large) => large,
        JsonValueKind.Number => new BsonDecimal128(Decimal128.Parse(element.GetRawText())),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => BsonNull.Value,
    };
}
