namespace Parking.Application.Messaging;

/// <summary>Configuration section <c>Outbox</c>.</summary>
public sealed record OutboxPublisherSettings
{
    public const string SectionName = "Outbox";

    public int BatchSize { get; init; } = 100;

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);
}
