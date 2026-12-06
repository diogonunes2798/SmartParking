namespace Parking.LoadTests;

/// <summary>A slot of the catalogue, its active sensor and the zone whose profile it follows.</summary>
internal sealed record LoadSlot(Guid SlotId, Guid SensorId, int Zone);
