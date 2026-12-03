namespace Parking.UnitTests.Simulator;

/// <summary>SHA-256 of the NDJSON output recorded when the generator was accepted (step 3 of F3).</summary>
internal static class RecordedHashes
{
    public const string Seed42 = "9be8a21e39ca3821744b71e2da2b295ee63124aa734e210cf389f38d7ac76c2c";

    /// <summary>SHA-256 of the profiled events of seed 42 (F5 step 3).</summary>
    public const string ProfiledSeed42 = "0117a164436bc3d68652342c010320bd0a284a1e22696862835d300e28ace5e3";
}
