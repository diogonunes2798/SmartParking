using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

/// <summary>Readiness: the Redis primary answers <c>PING</c>.</summary>
internal sealed class RedisHealthCheck(
    RedisConnection connection, [FromKeyedServices(RedisConnectionKeys.Reads)] RedisConnection reads) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var multiplexer = await connection.GetAsync(cancellationToken);
            // StackExchange.Redis takes no token; the registration timeout bounds the wait.
            await multiplexer.GetDatabase().PingAsync().WaitAsync(cancellationToken);
            if (!ReferenceEquals(reads, connection))
            {
                var readMultiplexer = await reads.GetAsync(cancellationToken);
                await readMultiplexer.GetDatabase().PingAsync().WaitAsync(cancellationToken);
            }
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException or OperationCanceledException)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Redis is unreachable.", exception);
        }
    }
}
