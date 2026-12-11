using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Lifecycle;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG: <c>archive_batches</c>, a handful of documents per run of the lifecycle.</summary>
internal sealed class MongoArchiveCatalog(IMongoDatabase database, TimeProvider clock) : IArchiveCatalog
{
    private readonly IMongoCollection<BsonDocument> batches = database.GetCollection<BsonDocument>(MonolithicCollections.ArchiveBatches);

    public async Task AddAsync(ArchiveBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var now = clock.GetUtcNow().UtcDateTime;
        await batches.InsertOneAsync(
            new BsonDocument
            {
                { "_id", MongoFilters.Uuid(batch.Id) },
                { "state", batch.State.ToString() },
                { "fileName", batch.File.FileName },
                { "documentCount", batch.File.Count },
                { "sha256", batch.File.Sha256 },
                { "boundary", batch.Boundary.UtcDateTime },
                { "createdAt", now },
                { "updatedAt", now },
            },
            cancellationToken: cancellationToken);
    }

    public Task SetStateAsync(Guid batchId, ArchiveBatchState state, CancellationToken cancellationToken) =>
        batches.UpdateOneAsync(
            MongoFilters.By("_id", batchId),
            new BsonDocument("$set", new BsonDocument { { "state", state.ToString() }, { "updatedAt", clock.GetUtcNow().UtcDateTime } }),
            cancellationToken: cancellationToken);

    public async Task<IReadOnlyList<ArchiveBatch>> ListUnfinishedAsync(CancellationToken cancellationToken)
    {
        var unfinished = await batches
            .Find(BsonDocument.Parse("""{ "state": { "$in": ["Exported", "Verified"] } }"""))
            .Sort(Builders<BsonDocument>.Sort.Ascending("createdAt").Ascending("_id"))
            .ToListAsync(cancellationToken);
        return
        [
            .. unfinished.Select(batch => new ArchiveBatch(
                batch["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard),
                Enum.Parse<ArchiveBatchState>(batch["state"].AsString),
                new ArchiveFile(batch["fileName"].AsString, batch["documentCount"].ToInt32(), batch["sha256"].AsString),
                new DateTimeOffset(batch["boundary"].ToUniversalTime(), TimeSpan.Zero))),
        ];
    }
}
