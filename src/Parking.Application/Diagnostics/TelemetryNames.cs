namespace Parking.Application.Diagnostics;

/// <summary>
/// Names of the application's <c>ActivitySource</c>s and <c>Meter</c>. The code that emits spans and
/// the hosts' telemetry registration (<c>Parking.Telemetry</c>) share them, because a source that is
/// not registered by name is silently dropped (F3 step 12a).
/// </summary>
public static class TelemetryNames
{
    /// <summary>The publish of an accepted event to stream:occupancy, by the API and the republisher.</summary>
    public const string IngestionSource = "Parking.Ingestion";

    /// <summary>The projectors' processing of a stream message.</summary>
    public const string ProjectionSource = "Parking.Projection";

    /// <summary>Calls to Redis that are worth a span of their own (the Lua script).</summary>
    public const string RedisSource = "Parking.Redis";

    /// <summary>The application's metrics (the consistency window, F3 step 12b).</summary>
    public const string Meter = "Parking";
}
