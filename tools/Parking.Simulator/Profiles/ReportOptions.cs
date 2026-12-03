namespace Parking.Simulator.Profiles;

/// <summary>
/// Each sensor reports once per <paramref name="ReportInterval"/> (spec table 9: 300 s; 3000 s is
/// the 10 % history), over the profile's window or its first <paramref name="Duration"/>.
/// </summary>
internal sealed record ReportOptions(int Seed, TimeSpan ReportInterval, string SensorType = "magnetic-v1", TimeSpan? Duration = null);
