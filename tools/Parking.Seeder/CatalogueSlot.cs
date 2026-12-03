namespace Parking.Seeder;

/// <summary><paramref name="Zone"/> is the index of the demand profile the slot follows.</summary>
internal sealed record CatalogueSlot(Guid SlotId, Guid SensorId, Guid ParkId, Guid ZoneId, int Zone);
