using Microsoft.AspNetCore.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Infrastructure.Mongo;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Mongo;

/// <summary>
/// mongodb.md, Indexes: the initializer creates the indexes of spec section 6.2 and the TTL of
/// rejected_events (F3-D8), and running it again changes nothing.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MongoIndexTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    [Fact]
    public async Task Initialize_Twice_CreatesTheSpecifiedIndexesOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = mongo.Client.GetDatabase($"indexes_{Guid.CreateVersion7():N}");
        var initializer = new MongoIndexInitializer(database);

        await initializer.InitializeAsync(ct);
        await initializer.InitializeAsync(ct);

        var events = await IndexesAsync(database, "occupancy_events", ct);
        Assert.Equal(["_id_", "ix_park_occurred", "ix_pending_received", "ix_received", "ix_slot_occurred_desc", "ttl_expire_at"], events.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new BsonDocument { { "parkId", 1 }, { "occurredAt", 1 } }, events["ix_park_occurred"]["key"]);
        Assert.Equal(new BsonDocument { { "slotId", 1 }, { "occurredAt", -1 } }, events["ix_slot_occurred_desc"]["key"]);
        Assert.Equal(new BsonDocument("receivedAt", 1), events["ix_received"]["key"]);
        Assert.Equal(new BsonDocument { { "pending", 1 }, { "receivedAt", 1 } }, events["ix_pending_received"]["key"]);
        Assert.Equal(new BsonDocument("pending", true), events["ix_pending_received"]["partialFilterExpression"]);
        Assert.Equal(new BsonDocument("expireAt", 1), events["ttl_expire_at"]["key"]);
        Assert.Equal(0, events["ttl_expire_at"]["expireAfterSeconds"].ToInt32());

        var rejected = await IndexesAsync(database, "rejected_events", ct);
        Assert.Equal(["_id_", "ttl_expire_at"], rejected.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(0, rejected["ttl_expire_at"]["expireAfterSeconds"].ToInt32());
    }

    [Fact]
    public async Task ApiStartup_RunsTheInitializerOnTheApplicationDatabase()
    {
        var ct = TestContext.Current.CancellationToken;
        var database = $"startup_{Guid.CreateVersion7():N}";
        await using var factory = new ApiFactory(postgres, mongo, redis);
        await using var api = factory.WithWebHostBuilder(builder => builder.UseSetting("Mongo:Database", database));

        _ = api.Services;

        var deadline = DateTime.UtcNow.AddSeconds(30);
        Dictionary<string, BsonDocument> indexes;
        do
        {
            indexes = await IndexesAsync(mongo.Client.GetDatabase(database), "occupancy_events", ct);
            if (indexes.Count == 6 || DateTime.UtcNow > deadline)
            {
                break;
            }

            await Task.Delay(200, ct);
        }
        while (true);

        Assert.Equal(6, indexes.Count);
    }

    private static async Task<Dictionary<string, BsonDocument>> IndexesAsync(IMongoDatabase database, string collection, CancellationToken ct)
    {
        using var cursor = await database.GetCollection<BsonDocument>(collection).Indexes.ListAsync(ct);
        return (await cursor.ToListAsync(ct)).ToDictionary(index => index["name"].AsString, StringComparer.Ordinal);
    }
}
