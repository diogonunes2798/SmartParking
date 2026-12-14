using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.Mongo.Monolithic;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Mongo.Monolithic;

/// <summary>
/// The role of V-MG (deploy/mongo/parking-roles-vmg.js): the application creates its indexes and reads and
/// writes its collections, but the audit log is append-only and nothing is ever removed. A single node with
/// authentication: what the role grants does not depend on the replica set (the transactions run in the other tests).
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "L2")]
public sealed class MonolithicRoleTests(AuthVmgMongoFixture mongo) : IClassFixture<AuthVmgMongoFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Schema_AsParkingApp_CreatesEveryIndex()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(new MongoSettings())
            .AddMongoInfrastructure(mongo.AppConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddMongoMonolithicCommands()
            .BuildServiceProvider();

        await services.GetRequiredService<MonolithicSchema>().EnsureAsync(Ct);

        var parking = new MongoClient(mongo.AppConnectionString).GetDatabase("parking");
        var names = await (await parking.GetCollection<BsonDocument>("sessions").Indexes.ListAsync(Ct)).ToListAsync(Ct);
        Assert.Contains(names, index => index["name"] == "uq_sessions_open_slot");
    }

    [Fact]
    public async Task AuditEntries_AsParkingApp_CanBeAddedAndReadButNeverChanged()
    {
        var audit = new MongoClient(mongo.AppConnectionString).GetDatabase("parking").GetCollection<BsonDocument>("audit_entries");
        var id = new BsonBinaryData(Guid.CreateVersion7(), GuidRepresentation.Standard);
        await audit.InsertOneAsync(new BsonDocument { { "_id", id }, { "action", "opened" } }, cancellationToken: Ct);

        var read = await audit.Find(new BsonDocument("_id", id)).SingleAsync(Ct);
        await AssertUnauthorizedAsync(() => audit.UpdateOneAsync(new BsonDocument("_id", id), new BsonDocument("$set", new BsonDocument("action", "closed")), cancellationToken: Ct));
        await AssertUnauthorizedAsync(() => audit.ReplaceOneAsync(new BsonDocument("_id", id), new BsonDocument("_id", id), cancellationToken: Ct));
        await AssertUnauthorizedAsync(() => audit.DeleteOneAsync(new BsonDocument("_id", id), Ct));

        Assert.Equal("opened", read["action"].AsString);
    }

    [Fact]
    public async Task Server_RefusesWhatTheRoleDoesNotGrant()
    {
        var client = new MongoClient(mongo.AppConnectionString);
        var parking = client.GetDatabase("parking");
        var slots = parking.GetCollection<BsonDocument>("slots");
        await slots.InsertOneAsync(new BsonDocument("_id", Guid.NewGuid().ToString()), cancellationToken: Ct);
        await slots.UpdateOneAsync(FilterDefinition<BsonDocument>.Empty, new BsonDocument("$set", new BsonDocument("code", "A")), cancellationToken: Ct);

        await AssertUnauthorizedAsync(() => slots.DeleteManyAsync(FilterDefinition<BsonDocument>.Empty, Ct));
        await AssertUnauthorizedAsync(() => parking.DropCollectionAsync("slots", Ct));
        await AssertUnauthorizedAsync(() => client.DropDatabaseAsync("parking", Ct));
        await AssertUnauthorizedAsync(() => parking.GetCollection<BsonDocument>("somewhere_else").InsertOneAsync(new BsonDocument(), cancellationToken: Ct));
        await AssertUnauthorizedAsync(() => client.GetDatabase("other").GetCollection<BsonDocument>("c").InsertOneAsync(new BsonDocument(), cancellationToken: Ct));
    }

    private static async Task AssertUnauthorizedAsync(Func<Task> action)
    {
        var exception = await Assert.ThrowsAnyAsync<MongoException>(action);
        Assert.Contains("not authorized", exception.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
