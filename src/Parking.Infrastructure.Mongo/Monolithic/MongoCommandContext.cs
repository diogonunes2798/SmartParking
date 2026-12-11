using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using Parking.Application.Analytics;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>
/// What one request read to change, added, audited and has to count as revenue: the repositories fill it and
/// <see cref="MongoUnitOfWork"/> writes it all in one transaction. No repository writes by itself, so nothing
/// can commit outside that transaction.
/// </summary>
internal sealed class MongoCommandContext(IMongoDatabase database)
{
    public const string RevisionElement = "_rev";

    private readonly Dictionary<(string Collection, Guid Id), TrackedDocument> tracked = [];

    /// <summary>In the order they were read or added.</summary>
    private readonly List<TrackedDocument> documents = [];

    public IReadOnlyList<TrackedDocument> Documents => documents;

    public List<BsonDocument> Audit { get; } = [];

    public List<RevenueEntry> Revenue { get; } = [];

    public IMongoCollection<BsonDocument> Collection(string name) => database.GetCollection<BsonDocument>(name);

    public void Add(string collection, Guid id, object entity)
    {
        var document = new TrackedDocument { Collection = collection, Entity = entity };
        tracked.Add((collection, id), document);
        documents.Add(document);
    }

    /// <summary>Reads without tracking: changes to what it returns are never saved.</summary>
    public async Task<List<T>> ReadAsync<T>(
        string collection,
        BsonDocument filter,
        CancellationToken cancellationToken,
        FindOptions? options = null,
        SortDefinition<BsonDocument>? sort = null)
    {
        var find = Collection(collection).Find(filter, options);
        if (sort is not null)
        {
            find = find.Sort(sort);
        }

        var stored = await find.ToListAsync(cancellationToken);
        return [.. stored.Select(document => BsonSerializer.Deserialize<T>(document))];
    }

    /// <summary>Reads to change: one instance per document in a request, as an identity map.</summary>
    public async Task<List<T>> TrackAsync<T>(string collection, BsonDocument filter, CancellationToken cancellationToken, bool touch = false)
        where T : class
    {
        var stored = await Collection(collection).Find(filter).ToListAsync(cancellationToken);
        var entities = new List<T>(stored.Count);
        foreach (var document in stored)
        {
            var id = document["_id"].AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
            if (!tracked.TryGetValue((collection, id), out var known))
            {
                var entity = BsonSerializer.Deserialize<T>(document);
                var revision = document.GetValue(RevisionElement, 0L).ToInt64();
                // Compared with what the entity serialises to, so reading it alone is never a change.
                known = new TrackedDocument { Collection = collection, Entity = entity, Stored = entity.ToBsonDocument(), Revision = revision };
                tracked.Add((collection, id), known);
                documents.Add(known);
            }

            known.Touch |= touch;
            entities.Add((T)known.Entity);
        }

        return entities;
    }

    public void Clear()
    {
        tracked.Clear();
        documents.Clear();
        Audit.Clear();
        Revenue.Clear();
    }
}
