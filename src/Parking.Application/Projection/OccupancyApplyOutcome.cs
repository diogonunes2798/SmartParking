namespace Parking.Application.Projection;

/// <summary>What applying an occupancy event did to the state (the Lua script's result, F3-LUA).</summary>
public enum OccupancyApplyOutcome
{
    /// <summary>The event was the newest and changed the slot's state.</summary>
    Changed,

    /// <summary>The event was the newest and repeated the state (counters unchanged).</summary>
    Applied,

    /// <summary>An older event than the one stored; the state was already visible.</summary>
    Stale,

    /// <summary>The event already stored; the state was already visible.</summary>
    Duplicate,
}
