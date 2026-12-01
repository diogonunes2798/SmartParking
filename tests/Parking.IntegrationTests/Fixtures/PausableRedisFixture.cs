using StackExchange.Redis;
using Testcontainers.Redis;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// A Redis container of its own, for tests that pause it (F3 step 9). Pausing keeps the host port
/// and the TCP connections, so clients wait instead of failing at once. Never pause the shared
/// <see cref="RedisFixture"/>: the tests running in parallel would stall.
/// </summary>
public sealed class PausableRedisFixture : IAsyncLifetime
{
    private readonly RedisContainer container = new RedisBuilder(TestImages.Redis).Build();

    public IConnectionMultiplexer Connection { get; private set; } = null!;

    public string ConnectionString => container.GetConnectionString();

    public Task PauseAsync(CancellationToken ct) => container.PauseAsync(ct);

    public Task UnpauseAsync(CancellationToken ct) => container.UnpauseAsync(ct);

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
