namespace Parking.Application.Ingestion;

/// <summary>
/// Configuration section <c>Ingestion</c> (plan F3 step 4, decisions 2a, 3a and 7a).
/// </summary>
public sealed record IngestionSettings
{
    public const string SectionName = "Ingestion";

    /// <summary>Largest body read; a longer one is rejected as <c>validation-failed</c>.</summary>
    public int MaxBodyBytes { get; init; } = 64 * 1024;

    /// <summary>Bytes of a rejected body kept in rejected_events.</summary>
    public int StoredBodyBytes { get; init; } = 16 * 1024;

    /// <summary>How far <c>occurredAt</c> may be ahead of the clock.</summary>
    public TimeSpan MaxClockSkew { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Full reload period of the enrichment map (Q11, F3-D3).</summary>
    public TimeSpan TopologyRefreshInterval { get; init; } = TimeSpan.FromSeconds(30);
}
