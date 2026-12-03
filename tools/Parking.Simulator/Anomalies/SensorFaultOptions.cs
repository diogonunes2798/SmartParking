namespace Parking.Simulator.Anomalies;

/// <summary>
/// Faulty sensors, none unless asked: <paramref name="SkewedSensors"/> with a clock wrong by up to
/// <paramref name="MaxSkew"/>, and <paramref name="SilentSensors"/> that send nothing for
/// <paramref name="SilentFor"/> from <paramref name="SilentFrom"/>.
/// </summary>
internal sealed record SensorFaultOptions(
    int Seed,
    int SkewedSensors = 0,
    TimeSpan MaxSkew = default,
    int SilentSensors = 0,
    DateTimeOffset SilentFrom = default,
    TimeSpan SilentFor = default);
