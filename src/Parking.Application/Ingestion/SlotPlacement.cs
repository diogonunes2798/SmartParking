namespace Parking.Application.Ingestion;

/// <summary>Where a slot is and which sensor is active on it (Q11 enrichment map).</summary>
public sealed record SlotPlacement(Guid SlotId, Guid ParkId, Guid ZoneId, Guid? ActiveSensorId);
