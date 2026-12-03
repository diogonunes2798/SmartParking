namespace Parking.UnitTests.Simulator;

/// <summary>SHA-256 of the NDJSON output recorded when the generator was accepted (step 3 of F3).</summary>
internal static class RecordedHashes
{
    public const string Seed42 = "9be8a21e39ca3821744b71e2da2b295ee63124aa734e210cf389f38d7ac76c2c";

    /// <summary>SHA-256 of the profiled events of seed 42 (F5 step 3).</summary>
    public const string ProfiledSeed42 = "8e067de28fa41d8fd0bedfad4b4a654ded77166ef760853bbb426d627dc04564";

    /// <summary>SHA-256 of the demand profile of seed 42, 28 days, 6 zones (F5 step 3).</summary>
    public const string DemandProfileSeed42 = "cde7e449a9d766eacb7d22cd4efebec13377a64cf767e431649a6c304f86d1b9";
}
