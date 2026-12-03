namespace Parking.Simulator.Realism;

/// <summary>A zone's occupied share per hour of one day type, measured against its defined curve (per mille).</summary>
internal sealed record CurveRow(
    int Zone,
    string Kind,
    string DayType,
    double Correlation,
    double MeanAbsoluteDeviation,
    IReadOnlyList<double> Measured,
    IReadOnlyList<double> Target);
