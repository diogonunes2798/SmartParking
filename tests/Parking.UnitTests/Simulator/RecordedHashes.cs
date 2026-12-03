namespace Parking.UnitTests.Simulator;

/// <summary>SHA-256 of the NDJSON output recorded when the generator was accepted (step 3 of F3).</summary>
internal static class RecordedHashes
{
    public const string Seed42 = "9be8a21e39ca3821744b71e2da2b295ee63124aa734e210cf389f38d7ac76c2c";

    /// <summary>SHA-256 of the profiled events of seed 42 (F5 step 3).</summary>
    public const string ProfiledSeed42 = "eb617536239ca98469e97bb6cbd9a8b33e13bc5623e8bf320f76f533c5483e1a";

    /// <summary>SHA-256 of the demand profile of seed 42, 28 days, 6 zones (F5 step 3).</summary>
    public const string DemandProfileSeed42 = "816f844d14e769aae11b47b5d19abe69693dd4dc9e465eba125d2e65877d5c7a";
}
