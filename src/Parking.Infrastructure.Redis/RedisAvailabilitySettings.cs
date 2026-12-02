namespace Parking.Infrastructure.Redis;

/// <summary>
/// Configuration section <c>Redis:Availability</c>. <see cref="ReadyKey"/> is the marker the
/// rebuild sets once the state is rebuilt (spec section 6.3, 7.3: <c>state:ready</c>); it is
/// configurable so tests that need it missing and present do not share one key.
/// </summary>
public sealed record RedisAvailabilitySettings
{
    public const string SectionName = "Redis:Availability";

    public string ReadyKey { get; init; } = "state:ready";

    /// <summary>Holds the token of the rebuild under way (F4-REBUILD).</summary>
    public string RebuildKey { get; init; } = "state:rebuild";
}
