using Parking.Application.Projection;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// Applies an event with <c>occupancy.lua</c> (F3-LUA). Every outcome (changed, applied, stale,
/// duplicate) counts as applied. A script error on a well-formed message would be a defect, not
/// bad input, so it propagates and stops the pass instead of silently dropping events (F3-PROJ).
/// </summary>
internal sealed class RedisOccupancyStateProjection(RedisConnection connection) : IOccupancyStateProjection
{
    public async Task ApplyAsync(OccupancyStreamMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        await OccupancyScript.ApplyEventAsync(db, new OccupancyChange(message.SlotId, message.EventId, message.Type, message.OccurredAtMs), cancellationToken);
    }
}
