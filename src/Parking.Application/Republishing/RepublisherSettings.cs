namespace Parking.Application.Republishing;

/// <summary>Configuration section <c>Republisher</c> (spec section 7.1, step 7; F3-REPUB).</summary>
public sealed record RepublisherSettings
{
    public const string SectionName = "Republisher";

    /// <summary>Time between rounds.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How long an event stays <c>pending</c> after <c>receivedAt</c> before it is republished (spec: 30 s).</summary>
    public TimeSpan Age { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Events per batch (spec: bounded batches); a round runs batches until none are left.</summary>
    public int BatchSize { get; init; } = 100;

    /// <summary>Above this projector backlog a round stops, so a lagging projector is not flooded with duplicates.</summary>
    public long MaxBacklog { get; init; } = 1000;
}
