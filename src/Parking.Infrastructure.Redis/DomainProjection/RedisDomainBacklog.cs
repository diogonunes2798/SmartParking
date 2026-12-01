using Parking.Application.Messaging;

namespace Parking.Infrastructure.Redis.DomainProjection;

/// <summary>The backlog of a consumer group of stream:domain, for the outbox reconciler; the group is named after the consumer.</summary>
internal sealed class RedisDomainBacklog(RedisConnection connection, RedisStreamSettings streams) : IDomainBacklog
{
    public Task<long> GetAsync(string consumer, CancellationToken cancellationToken) =>
        StreamBacklog.ReadAsync(connection, streams.DomainStreamKey, consumer, cancellationToken);
}
