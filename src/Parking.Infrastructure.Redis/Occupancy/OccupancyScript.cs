using System.Diagnostics;
using System.Globalization;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// Runs <c>occupancy.lua</c> (embedded resource). The string overload of
/// <c>ScriptEvaluateAsync</c> uses SCRIPT LOAD and EVALSHA and re-issues the call when Redis
/// answers NOSCRIPT (its script cache is empty after a restart or a lost Redis, H1), so no
/// caller handles NOSCRIPT. StackExchange.Redis takes no token; <c>WaitAsync</c> stops waiting.
/// </summary>
internal static class OccupancyScript
{
    private static readonly string Source = LoadSource();

    public static Task<OccupancyScriptResult> ApplyEventAsync(IDatabaseAsync database, OccupancyChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        return RunAsync(
            database,
            ["event", change.SlotId.ToString(), change.EventId.ToString(), change.Type, change.OccurredAtMs.ToString(CultureInfo.InvariantCulture)],
            cancellationToken);
    }

    public static Task<OccupancyScriptResult> ApplySlotAsync(IDatabaseAsync database, SlotConfiguration slot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slot);
        return RunAsync(
            database,
            ["slot", slot.SlotId.ToString(), slot.Version.ToString(CultureInfo.InvariantCulture), slot.ParkId.ToString(), slot.VehicleType, slot.IsActive ? "1" : "0"],
            cancellationToken);
    }

    public static Task<OccupancyScriptResult> ApplyParkAsync(IDatabaseAsync database, ParkConfiguration park, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(park);
        return RunAsync(
            database,
            [
                "park",
                park.ParkId.ToString(),
                park.Version.ToString(CultureInfo.InvariantCulture),
                park.ZoneId.ToString(),
                park.OperatorId.ToString(),
                park.Name,
                park.Capacity.ToString(CultureInfo.InvariantCulture),
                park.Type,
                park.Latitude.ToString("R", CultureInfo.InvariantCulture),
                park.Longitude.ToString("R", CultureInfo.InvariantCulture),
            ],
            cancellationToken);
    }

    private static async Task<OccupancyScriptResult> RunAsync(IDatabaseAsync database, RedisValue[] arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        // Named after the script and its operation (event, slot, park); a child of the caller's span.
        using var activity = RedisTelemetry.Source.StartActivity($"occupancy.lua {arguments[0]}", ActivityKind.Client);
        activity?.SetTag("db.system.name", "redis");
        activity?.SetTag("db.operation.name", "EVALSHA");
        activity?.SetTag("parking.script.operation", (string?)arguments[0]);

        var reply = await database.ScriptEvaluateAsync(Source, keys: null, values: arguments).WaitAsync(cancellationToken);
        return (string?)reply switch
        {
            "changed" => OccupancyScriptResult.Changed,
            "applied" => OccupancyScriptResult.Applied,
            "stale" => OccupancyScriptResult.Stale,
            "duplicate" => OccupancyScriptResult.Duplicate,
            var other => throw new InvalidOperationException($"Unexpected reply from occupancy.lua: '{other}'."),
        };
    }

    private static string LoadSource()
    {
        using var stream = typeof(OccupancyScript).Assembly.GetManifestResourceStream("Parking.Infrastructure.Redis.Occupancy.occupancy.lua")
            ?? throw new InvalidOperationException("occupancy.lua is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
