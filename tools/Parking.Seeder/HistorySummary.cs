namespace Parking.Seeder;

/// <summary>
/// What the history command loaded. <paramref name="Sha256"/> is over the event ids, instants and
/// types in generation order, which do not depend on the catalogue's ids: the same options give it.
/// </summary>
internal sealed record HistorySummary(long Events, int Slots, string Sha256);
