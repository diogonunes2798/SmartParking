namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>What the Lua script did (F3-LUA).</summary>
internal enum OccupancyScriptResult
{
    /// <summary>The event was newer and changed the slot's state.</summary>
    Changed,

    /// <summary>Stored: a newer event with the same state, or a newer configuration.</summary>
    Applied,

    /// <summary>Older than what is stored (an event by occurredAt then eventId; a configuration by version).</summary>
    Stale,

    /// <summary>The same event as the one stored.</summary>
    Duplicate,
}
