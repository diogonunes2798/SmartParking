using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Connectivity;

[Trait("Category", "Integration")]
public sealed class MongoConnectionTests(MongoFixture fixture)
{
    [Fact]
    public async Task Hello_AgainstFixture_ReportsReplicaSetPrimaryOnMongo9()
    {
        var ct = TestContext.Current.CancellationToken;
        var admin = fixture.Client.GetDatabase("admin");

        var hello = await admin.RunCommandAsync<BsonDocument>(new BsonDocument("hello", 1), cancellationToken: ct);
        var buildInfo = await admin.RunCommandAsync<BsonDocument>(new BsonDocument("buildInfo", 1), cancellationToken: ct);

        Assert.Equal(MongoFixture.ReplicaSetName, hello["setName"].AsString);
        Assert.True(hello["isWritablePrimary"].AsBoolean);
        Assert.StartsWith("9.0.", buildInfo["version"].AsString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InsertOne_WithMajorityJournaledWriteConcern_IsAcknowledged()
    {
        var ct = TestContext.Current.CancellationToken;
        var collection = fixture.Client.GetDatabase("connectivity")
            .GetCollection<BsonDocument>("probe")
            .WithWriteConcern(new WriteConcern(WriteConcern.WMajority.W, journal: true));
        var id = Guid.CreateVersion7().ToString();

        await collection.InsertOneAsync(new BsonDocument("_id", id), cancellationToken: ct);

        var stored = await collection.Find(new BsonDocument("_id", id)).CountDocumentsAsync(ct);
        Assert.Equal(1, stored);
    }
}
