namespace Parking.Application.Messaging;

/// <summary>Configuration section <c>OutboxReconciler</c> (spec section 7.2, step 4; Q10; F3-DOMAIN).</summary>
public sealed record OutboxReconcilerSettings
{
    public const string SectionName = "OutboxReconciler";

    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long after <c>published_at</c> a message without an inbox row is published again.</summary>
    public TimeSpan Age { get; init; } = TimeSpan.FromSeconds(60);

    public int BatchSize { get; init; } = 100;

    /// <summary>Above this backlog in any consumer group a round does not republish (it still cleans).</summary>
    public long MaxBacklog { get; init; } = 1000;
}
