namespace Parking.Seeder;

/// <summary>A session left open, with the positions of its driver and slot.</summary>
internal sealed record CatalogueSession(Guid SessionId, int Driver, int Slot);
