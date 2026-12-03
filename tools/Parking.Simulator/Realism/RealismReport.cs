namespace Parking.Simulator.Realism;

/// <summary>The result of the realism check, written as it is to a new file.</summary>
internal sealed record RealismReport(
    int Seed,
    string Commit,
    bool UncommittedChanges,
    IReadOnlyList<Criterion> Criteria,
    IReadOnlyList<long> NominalEventsPerDay,
    IReadOnlyList<long> HistoryEventsPerDay,
    double OccupationsPerSlotAndDay,
    double MeanOccupationMinutes,
    double HistoryOccupationsPerSlotAndDay,
    IReadOnlyList<int> FreedAfterEachLargeEvent,
    IReadOnlyList<CurveRow> Curves);
