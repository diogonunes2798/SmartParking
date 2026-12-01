using System.Diagnostics;
using Parking.Application.Diagnostics;

namespace Parking.Infrastructure.Redis.Ingestion;

/// <summary>The ingestion's <see cref="ActivitySource"/>; the hosts' telemetry registration adds it by name (F3 step 12a).</summary>
public static class IngestionTelemetry
{
    public const string SourceName = TelemetryNames.IngestionSource;

    internal static ActivitySource Source { get; } = new(SourceName);
}
