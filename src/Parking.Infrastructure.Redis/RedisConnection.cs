using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

/// <summary>
/// The shared Redis connection, opened asynchronously on first use (F1-REVIEW 4: no
/// synchronous Connect in a DI factory). With <c>AbortOnConnectFail=false</c> an unreachable
/// Redis still yields a multiplexer that reconnects in the background; a connect that throws
/// (bad configuration) is not cached, so the next call tries again.
/// </summary>
internal sealed class RedisConnection(ConfigurationOptions options, Action<IConnectionMultiplexer>? onOpened = null) : IAsyncDisposable, IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private IConnectionMultiplexer? connection;

    public async Task<IConnectionMultiplexer> GetAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref connection) is { } existing)
        {
            return existing;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (connection is null)
            {
                var opened = await ConnectionMultiplexer.ConnectAsync(options);
                onOpened?.Invoke(opened);
                Volatile.Write(ref connection, opened);
            }

            return connection;
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (connection is not null)
        {
            await connection.DisposeAsync();
        }

        gate.Dispose();
    }

    /// <summary>For containers disposed synchronously.</summary>
    public void Dispose()
    {
        connection?.Dispose();
        gate.Dispose();
    }
}
