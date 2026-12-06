namespace Parking.Seeder;

/// <summary>What the catalogue command created. Counts only.</summary>
internal sealed record CatalogueSummary(int Parks, int Slots, int Drivers, int OpenSessions);
