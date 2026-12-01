using Parking.Application.Projection;
using Parking.Application.Republishing;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>The occupancy projectors' backlog (see <see cref="StreamBacklog"/>) for the republisher.</summary>
internal sealed class RedisProjectionBacklog(RedisConnection connection, RedisStreamSettings streams, ProjectionSettings projection) : IProjectionBacklog
{
    public Task<long> GetAsync(CancellationToken cancellationToken) =>
        StreamBacklog.ReadAsync(connection, streams.OccupancyStreamKey, projection.GroupName, cancellationToken);
}
