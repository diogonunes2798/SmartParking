namespace Parking.Application.Rebuild;

/// <summary>Configuration section <c>Rebuild</c> (spec section 7.3; F4-REBUILD).</summary>
public sealed record RebuildSettings
{
    public const string SectionName = "Rebuild";

    public bool Enabled { get; init; } = true;

    /// <summary>How often the ready marker is checked.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);
}
