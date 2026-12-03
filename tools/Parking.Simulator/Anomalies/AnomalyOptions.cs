namespace Parking.Simulator.Anomalies;

/// <summary>
/// Anomalies per thousand events (guião F5, step 4: 1 % duplicates, 0.5 % out of order; 0.5 %
/// invalid is the project's choice). <paramref name="MaxDisplacement"/> bounds how many positions
/// later a duplicate or a late event is sent.
/// </summary>
internal sealed record AnomalyOptions(
    int Seed,
    int DuplicatePerMille = 10,
    int LatePerMille = 5,
    int InvalidPerMille = 5,
    int MaxDisplacement = 20);
