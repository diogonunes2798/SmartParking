namespace Parking.Application.Messaging;

/// <summary>Configuration section <c>Outbox</c>.</summary>
public sealed record OutboxPublisherSettings
{
    public const string SectionName = "Outbox";

    public int BatchSize { get; init; } = 100;

    /// <summary>
    /// How often the publisher looks for unpublished messages. It is the largest part of the
    /// configuration consistency window of G1 (P95 below 1 s): with 1 s, a change waited up to 1 s
    /// here and 0.2 s in the projector, so the worst case was above the threshold. 250 ms puts it
    /// near 0.45 s; the poll is a scan of a partial index on an outbox that is cleaned (F3-WINDOW).
    /// </summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);
}
