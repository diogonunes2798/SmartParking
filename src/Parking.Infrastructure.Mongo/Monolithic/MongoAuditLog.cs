using System.Text.Json;
using System.Text.Json.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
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
            { "data", BsonSerializer.Deserialize<BsonValue>(JsonSerializer.Serialize(record.Details, record.Details.GetType(), Options)) },
        });
    }
}
