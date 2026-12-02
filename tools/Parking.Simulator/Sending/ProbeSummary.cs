namespace Parking.Simulator.Sending;

/// <summary>The probe's ticks. A tick fails when any of its requests does; the gaps are those measured.</summary>
internal sealed record ProbeSummary(
    double IntervalMs, int Ticks, int Requests, int FailedRequests, int FailedTicks, int LongestFailedRun, double MeanGapMs, double MaxGapMs);
