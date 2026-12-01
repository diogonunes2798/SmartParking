namespace Parking.Application.DomainProjection;

/// <summary>
/// Configuration section <c>DomainProjection</c> (spec section 7.2, step 3; F3-DOMAIN). One
/// consumer group per logical consumer: the group of the configuration projector is named after
/// the consumer (<see cref="ConfigurationProjector.ConsumerName"/>), which is also its inbox name;
/// <see cref="ConsumerName"/> is the instance inside the group, by default the host name.
/// </summary>
public sealed record DomainProjectionSettings
{
    public const string SectionName = "DomainProjection";

    public string? ConsumerName { get; init; }

    public int BatchSize { get; init; } = 100;

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(200);

    public TimeSpan ClaimMinIdle { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan ClaimInterval { get; init; } = TimeSpan.FromSeconds(5);
}
