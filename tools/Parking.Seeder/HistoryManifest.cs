namespace Parking.Seeder;

/// <summary>
/// What was loaded. <paramref name="Sha256"/> covers each event's id, slot position, state and
/// instant in order, so it does not depend on the ids a catalogue got.
/// <paramref name="OccupiedAtEnd"/> are the positions of the slots whose last event is occupied: what a
/// rebuilt state must show, known from the generator and not from the event store.
/// </summary>
internal sealed record HistoryManifest(
    int Seed,
    int Days,
    double ReportSeconds,
    DateTimeOffset Start,
    DateTimeOffset End,
    int Slots,
    int Events,
    string Sha256,
    IReadOnlyList<int> OccupiedAtEnd,
    double ElapsedSeconds);
