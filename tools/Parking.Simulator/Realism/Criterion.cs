namespace Parking.Simulator.Realism;

/// <summary>One pre-registered criterion (decision F5-6), what was measured and whether it holds.</summary>
internal sealed record Criterion(string Id, string Rule, string Measured, bool Passed);
