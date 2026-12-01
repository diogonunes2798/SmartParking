using System.Diagnostics;

namespace Parking.Infrastructure.Redis.Ingestion;

/// <summary>The ingestion's <see cref="ActivitySource"/>; the tracing setup registers it by name (step 12).</summary>
public static class IngestionTelemetry
{
    public const string SourceName = "Parking.Ingestion";

    internal static ActivitySource Source { get; } = new(SourceName);
}
