using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;

namespace Parking.IntegrationTests.Security;

/// <summary>V-MG: every collection of the database that could hold a user's data.</summary>
internal sealed class MongoPersonalDataProbe(IMongoDatabase database) : IPersonalDataProbe
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Task<long> PlatesOfAsync(Guid userId)
    {
        var filter = new BsonDocument
        {
            { "userId", new BsonBinaryData(userId, GuidRepresentation.Standard) },
            {
                "$or", new BsonArray
                {
                    new BsonDocument("encryptedPlate", new BsonDocument("$ne", BsonNull.Value)),
                    new BsonDocument("plateIndex", new BsonDocument("$ne", BsonNull.Value)),
                }
            },
        };
        return Collection("vehicles").CountDocumentsAsync(filter, cancellationToken: Ct);
    }

    public Task<(string? Name, string? Email)> UserRowAsync(Guid id) => RowAsync("users", id, "encryptedName", "encryptedEmail");

    public Task<(string? Plate, string? Index)> VehicleRowAsync(Guid id) => RowAsync("vehicles", id, "encryptedPlate", "plateIndex");

    public Task<IReadOnlyList<string>> UserMessageReceiptsAsync() => Task.FromResult<IReadOnlyList<string>>([]);

    public async Task<string> FinancialRecordsAsync() => await TextAsync("sessions") + await TextAsync("payments");

    public async Task<string> DumpAsync()
    {
        var dump = new StringBuilder();
        var names = await (await database.ListCollectionNamesAsync(cancellationToken: Ct)).ToListAsync(Ct);
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            dump.AppendLine(await TextAsync(name));
        }

        return dump.ToString();
    }

    private IMongoCollection<BsonDocument> Collection(string name) => database.GetCollection<BsonDocument>(name);

    private async Task<string> TextAsync(string collection)
    {
        var documents = await Collection(collection).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync(Ct);
        // Without the revision, which says how often a document was written, not what it holds.
        return string.Join('\n', documents.Select(document =>
        {
            document.Remove("_rev");
            // Compact, as PostgreSQL writes a row, and with nothing escaped that a search would miss.
            using var json = JsonDocument.Parse(document.ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson }));
            return JsonSerializer.Serialize(json.RootElement, Compact);
        }).Order(StringComparer.Ordinal));
    }

    private async Task<(string?, string?)> RowAsync(string collection, Guid id, string first, string second)
    {
        var document = await Collection(collection)
            .Find(new BsonDocument("_id", new BsonBinaryData(id, GuidRepresentation.Standard)))
            .SingleAsync(Ct);
        string? Text(string element) => document[element].IsBsonNull ? null : document[element].AsString;
        return (Text(first), Text(second));
    }
}
