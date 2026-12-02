namespace Parking.Application.Lifecycle;

/// <summary>Configuration section <c>Lifecycle</c> (spec section 7.4; F4-LIFE). Off unless configured.</summary>
public sealed record LifecycleSettings
{
    public const string SectionName = "Lifecycle";

    /// <summary>The J1 switch: archive, expiry and inbox retention (Q5, F4-LIFE).</summary>
    public bool Enabled { get; init; }

    public int RetentionDays { get; init; } = 90;

    /// <summary>The least time between two runs; they follow the aggregation in the same loop.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromHours(1);

    /// <summary>The most events in one file.</summary>
    public int BatchSize { get; init; } = 5000;

    public string? ArchiveDirectory { get; init; }

    /// <summary>How much older than the oldest entry left in stream:domain an inbox row must be to go.</summary>
    public TimeSpan InboxMargin { get; init; } = TimeSpan.FromDays(1);
}
