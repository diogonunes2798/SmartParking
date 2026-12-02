using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Parking.IntegrationTests.Rebuild;

/// <summary>A Redis of its own for the tests that lose it (H1): they flush it, and the state keys are not namespaced.</summary>
public sealed class RebuildRedisFixture : IAsyncLifetime
{
    private readonly RedisContainer container = new RedisBuilder(TestImages.Redis).Build();

    public IConnectionMultiplexer Connection { get; private set; } = null!;

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        Connection = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString() + ",allowAdmin=true");
    }

    /// <summary>The total loss of Redis: every key, stream, group and cached script.</summary>
    public async Task LoseAsync()
    {
        var db = Connection.GetDatabase();
        await db.ExecuteAsync("FLUSHALL");
        await db.ExecuteAsync("SCRIPT", "FLUSH");
    }

    public async ValueTask DisposeAsync()
    {
        if (Connection is not null)
        {
            await Connection.DisposeAsync();
        }

        await container.DisposeAsync();
    }
}
