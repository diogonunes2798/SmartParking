using MongoDB.Bson;
using MongoDB.Driver;

namespace Parking.Infrastructure.Mongo;

/// <summary>
/// Creates the indexes of spec section 6.2 and mongodb.md (never by hand). Creating an index
/// that already exists with the same name and options does nothing, so this is idempotent.
/// The queries that use each index come in later steps, each with its plan test:
/// <c>ix_pending_received</c> (republisher), <c>ix_slot_occurred_desc</c> (rebuild),
/// <c>ix_received</c> (aggregation watermark), <c>ix_park_occurred</c> (reports by park).
/// </summary>
internal sealed class MongoIndexInitializer(IMongoDatabase database)
{
    private const string TtlName = "ttl_expire_at";

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var events = database.GetCollection<BsonDocument>(MongoCollections.OccupancyEvents);
        var keys = Builders<BsonDocument>.IndexKeys;
        await events.Indexes.CreateManyAsync(
            [
                new(keys.Ascending("parkId").Ascending("occurredAt"), new CreateIndexOptions { Name = "ix_park_occurred" }),
                new(keys.Ascending("slotId").Descending("occurredAt"), new CreateIndexOptions { Name = "ix_slot_occurred_desc" }),
                new(keys.Ascending("receivedAt"), new CreateIndexOptions { Name = "ix_received" }),
                new(
                    keys.Ascending("pending").Ascending("receivedAt"),
                    new CreateIndexOptions<BsonDocument>
                    {
                        Name = "ix_pending_received",
                        PartialFilterExpression = new BsonDocument("pending", true),
                    }),
                Ttl(),
            ],
            cancellationToken);

        await database.GetCollection<BsonDocument>(MongoCollections.RejectedEvents).Indexes
            .CreateOneAsync(Ttl(), cancellationToken: cancellationToken);
    }

    /// <summary>Expires a document at its <c>expireAt</c> (set only by the archive, or on rejection, F3-D8).</summary>
    private static CreateIndexModel<BsonDocument> Ttl() =>
        new(Builders<BsonDocument>.IndexKeys.Ascending("expireAt"), new CreateIndexOptions { Name = TtlName, ExpireAfter = TimeSpan.Zero });
}
