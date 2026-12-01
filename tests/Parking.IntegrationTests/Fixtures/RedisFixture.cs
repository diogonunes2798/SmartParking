using StackExchange.Redis;
using Testcontainers.Redis;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// One Redis container per test assembly. Single node, no TLS (decision F1-TC).
/// </summary>
public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer container = new RedisBuilder(TestImages.Redis).Build();

    public IConnectionMultiplexer Connection { get; private set; } = null!;

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        Connection = await ConnectionMultiplexer.ConnectAsync(container.GetConnectionString());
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
