namespace Parking.Application.Projection;

/// <summary>
/// Configuration section <c>Projection</c> (spec section 7.1, steps 5 to 7; F3-PROJ).
/// <see cref="ConsumerName"/> defaults to the host name, one per Workers container (Q9a).
/// </summary>
public sealed record ProjectionSettings
{
    public const string SectionName = "Projection";

    public string GroupName { get; init; } = "projectors";

    public string? ConsumerName { get; init; }

    public int BatchSize { get; init; } = 100;

    /// <summary>Wait after a pass that read nothing (polling; no blocking read on the shared connection).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(50);

    /// <summary>How long another consumer's message must be idle before this one claims it (XAUTOCLAIM).</summary>
    public TimeSpan ClaimMinIdle { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How often a pass also claims idle messages.</summary>
    public TimeSpan ClaimInterval { get; init; } = TimeSpan.FromSeconds(5);
}
