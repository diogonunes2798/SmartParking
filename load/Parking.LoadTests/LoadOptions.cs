namespace Parking.LoadTests;

/// <summary>What a run is told on the command line; the signing key comes from the environment, never from here.</summary>
internal sealed record LoadOptions(
    string Scenario,
    Uri BaseUrl,
    FileInfo? Authority,
    TimeSpan ClockOffset,
    int Seed,
    string Commit,
    bool Uncommitted,
    FileInfo Output,
    DateTimeOffset? Start,
    TimeSpan? Duration,
    TimeSpan? WarmUp,
    int LatePerMille,
    FileInfo? Pool,
    decimal? Rate,
    string Kind);
