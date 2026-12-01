using System.Diagnostics;
using Parking.Application.Diagnostics;

namespace Parking.Infrastructure.Redis;

/// <summary>Spans of Redis calls worth tracing: the Lua script that applies an event or a configuration change.</summary>
internal static class RedisTelemetry
{
    internal static ActivitySource Source { get; } = new(TelemetryNames.RedisSource);
}
