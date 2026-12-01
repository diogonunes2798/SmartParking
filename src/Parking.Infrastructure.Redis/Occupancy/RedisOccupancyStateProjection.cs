using Parking.Application.Projection;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// Applies an event with <c>occupancy.lua</c> (F3-LUA) and reports what it did, so the projector
/// records the consistency window only for a first application (F3 step 12b). A script error on a
/// well-formed message would be a defect, not bad input, so it propagates and stops the pass
/// instead of silently dropping events (F3-PROJ).
/// </summary>
internal sealed class RedisOccupancyStateProjection(RedisConnection connection) : IOccupancyStateProjection
{
    public async Task<OccupancyApplyOutcome> ApplyAsync(OccupancyStreamMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        var result = await OccupancyScript.ApplyEventAsync(db, new OccupancyChange(message.SlotId, message.EventId, message.Type, message.OccurredAtMs), cancellationToken);
        return result switch
        {
            OccupancyScriptResult.Changed => OccupancyApplyOutcome.Changed,
            OccupancyScriptResult.Applied => OccupancyApplyOutcome.Applied,
            OccupancyScriptResult.Stale => OccupancyApplyOutcome.Stale,
            OccupancyScriptResult.Duplicate => OccupancyApplyOutcome.Duplicate,
            var other => throw new InvalidOperationException($"Unexpected script result {other}."),
        };
    }
}
