using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

/// <summary>
/// The backlog of a consumer group from <c>XINFO GROUPS</c> (F3-REPUB, F3-DOMAIN): <c>lag</c>
/// (entries not yet delivered) plus <c>pel-count</c> (delivered, not acknowledged). Redis reports
/// <c>lag</c> as null while entries between the last delivered id and the end were deleted or
/// trimmed (the redis.io XINFO GROUPS page); then only the pending count is used, because the trims
/// are what the republisher and the reconciler repair. A missing stream key or group (a lost Redis,
/// H1) is a backlog of 0, or they would stop in the case they exist for (advisor point 2).
/// </summary>
internal static class StreamBacklog
{
    public static async Task<long> ReadAsync(RedisConnection connection, string stream, string group, CancellationToken cancellationToken)
    {
        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        StreamGroupInfo[] groups;
        try
        {
            groups = await db.StreamGroupInfoAsync(stream).WaitAsync(cancellationToken);
        }
        catch (RedisServerException exception) when (exception.Message.Contains("no such key", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var found = groups.FirstOrDefault(info => info.Name == group);
        return found.Name is null ? 0 : (found.Lag ?? 0) + found.PendingMessageCount;
    }
}
