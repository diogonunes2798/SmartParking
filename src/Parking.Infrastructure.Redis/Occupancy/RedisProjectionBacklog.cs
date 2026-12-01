using Parking.Application.Projection;
using Parking.Application.Republishing;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// The projectors' backlog from <c>XINFO GROUPS</c> (F3-REPUB): <c>lag</c> (entries not yet
/// delivered to the group) plus <c>pel-count</c> (delivered, not acknowledged). Redis reports
/// <c>lag</c> as null while entries between the last delivered id and the end were deleted or
/// trimmed (the redis.io XINFO GROUPS page); then only the pending count is used, because the
/// trims are exactly what the republisher repairs. A missing stream key or group (a lost Redis,
/// H1) is a backlog of 0, or the republisher would stop in the case it exists for (advisor point 2).
/// </summary>
internal sealed class RedisProjectionBacklog(RedisConnection connection, RedisStreamSettings streams, ProjectionSettings projection) : IProjectionBacklog
{
    public async Task<long> GetAsync(CancellationToken cancellationToken)
    {
        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        StreamGroupInfo[] groups;
        try
        {
            groups = await db.StreamGroupInfoAsync(streams.OccupancyStreamKey).WaitAsync(cancellationToken);
        }
        catch (RedisServerException exception) when (exception.Message.Contains("no such key", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var group = groups.FirstOrDefault(info => info.Name == projection.GroupName);
        return group.Name is null ? 0 : (group.Lag ?? 0) + group.PendingMessageCount;
    }
}
