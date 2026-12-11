using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Application.Lifecycle;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary>
/// H and V-MG, whose event logs are the same collection. The TTL index is dropped, so what the lifecycle marked stays readable; the TTL monitor itself
/// is MongoDB's and <see cref="ExpireNowAsync"/> stands in for it.
/// </summary>
internal sealed class MongoLifecycleWorld : LifecycleWorld
{
    private MongoFixture mongo = null!;

    private IMongoCollection<BsonDocument> Events =>
        mongo.Client.GetDatabase(Aggregation.MongoDatabase).GetCollection<BsonDocument>("occupancy_events");

    public static async Task<MongoLifecycleWorld> CreateAsync(
        PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, int slots, bool enabled, Action<IServiceCollection>? configure,
        string variant = "H")
    {
        var world = new MongoLifecycleWorld { mongo = mongo };
        var aggregation = await AggregationWorld.CreateAsync(
            postgres, mongo, redis, Now, settings: world.Settings(enabled), configure: configure, variant: variant);
        // The indexes as in production, the selection hints one of them; without the TTL, see above.
        await aggregation.Services.GetRequiredService<MongoIndexInitializer>().InitializeAsync(Ct);
        await aggregation.Services.GetRequiredService<IMongoDatabase>().GetCollection<BsonDocument>("occupancy_events")
            .Indexes.DropOneAsync("ttl_expire_at", Ct);
        await world.StartAsync(aggregation, slots);
        return world;
    }

    public override Task ProjectAllAsync() =>
        Events.UpdateManyAsync(new BsonDocument(), new BsonDocument("$unset", new BsonDocument("pending", "")), cancellationToken: Ct);

    /// <summary>The projector clears one event only.</summary>
    public Task ProjectAsync(Guid id) =>
        Events.UpdateOneAsync(Id(id), new BsonDocument("$unset", new BsonDocument("pending", "")), cancellationToken: Ct);

    public override async Task<List<Guid>> ExpiringAsync()
    {
        var stored = await Events.Find(new BsonDocument()).ToListAsync(Ct);
        var kept = stored.Where(document => !document.Contains("expireAt")).Select(document => Uuid(document["_id"])).ToHashSet();
        return [.. Appended.Where(id => !kept.Contains(id))];
    }

    public override async Task<bool> IsKeptAsync(Guid id) =>
        await Events.Find(Id(id)).FirstOrDefaultAsync(Ct) is { } document && !document.Contains("expireAt");

    public async Task<BsonDocument> DocumentAsync(Guid id) => await Events.Find(Id(id)).SingleAsync(Ct);

    public override Task ExpireNowAsync() =>
        Events.DeleteManyAsync(new BsonDocument("expireAt", new BsonDocument("$ne", BsonNull.Value)), Ct);

    public override Task SetReceivedAtAsync(Guid id, DateTimeOffset receivedAt) =>
        Events.UpdateOneAsync(Id(id), new BsonDocument("$set", new BsonDocument("receivedAt", receivedAt.UtcDateTime)), cancellationToken: Ct);

    public override async Task AssertExpiringOnlyIfArchivedAsync()
    {
        var archived = (await VerifiedLinesAsync()).Select(BsonDocument.Parse).ToDictionary(document => Uuid(document["_id"]));
        foreach (var id in await ExpiringAsync())
        {
            Assert.True(archived.TryGetValue(id, out var copy), $"Event {id} expires without being in a verified file.");
            if (await Events.Find(Id(id)).FirstOrDefaultAsync(Ct) is { } stored)
            {
                stored.Remove("expireAt");
                Assert.Equal(stored, copy);
            }
        }
    }

    private static BsonDocument Id(Guid id) => new("_id", new BsonBinaryData(id, GuidRepresentation.Standard));

    private static Guid Uuid(BsonValue value) => value.AsBsonBinaryData.ToGuid(GuidRepresentation.Standard);
}
