using MongoDB.Driver;
using Testcontainers.MongoDb;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// One MongoDB container per test assembly, started as a single-node replica set
/// so majority write concern, journaling and transactions behave as in rs0
/// (decision F1-TC).
/// </summary>
public sealed class MongoFixture : IAsyncLifetime
{
    public const string ReplicaSetName = "rs0";

    private readonly MongoDbContainer container = new MongoDbBuilder(TestImages.MongoDb)
        .WithReplicaSet(ReplicaSetName)
        .Build();

    public IMongoClient Client { get; private set; } = null!;

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        Client = new MongoClient(container.GetConnectionString());
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        await container.DisposeAsync();
    }
}
