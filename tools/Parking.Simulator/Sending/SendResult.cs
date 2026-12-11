namespace Parking.Simulator.Sending;

/// <summary>
/// What a run measured. <see cref="UnavailableSeconds"/> is the failed probe ticks times the probe
/// interval (F4-I1); <see cref="Failures"/> holds the first twenty, described.
/// </summary>
internal sealed record SendResult(
    double DurationSeconds,
    double ChangeStartedAtSeconds,
    double ChangeDurationSeconds,
    double? FirstNewTypeAcceptedAfterSeconds,
    int NewSensors,
    double UnavailableSeconds,
    ProbeSummary Probe,
    LoadSummary Load,
    LatencySummary Latency,
    IReadOnlyList<string> Failures,
    IReadOnlyList<Guid> NewSlotIds);
