namespace Parking.Application.Analytics;

/// <summary>Configuration section <c>Aggregation</c> (spec section 7.4; F4-AGG).</summary>
public sealed record AggregationSettings
{
    public const string SectionName = "Aggregation";

    /// <summary>How often a run starts.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>An hour is computed once it ended at least this long ago.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Each run reads again the events received this long before the last run, which covers writes
    /// confirmed after their <c>receivedAt</c> and clocks that disagree.
    /// </summary>
    public TimeSpan Overlap { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Hours computed and committed together.</summary>
    public int ChunkHours { get; init; } = 24;
}
