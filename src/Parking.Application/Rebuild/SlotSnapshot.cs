namespace Parking.Application.Rebuild;

/// <summary>A slot's configuration as the availability state keeps it, with the entity's version.</summary>
public sealed record SlotSnapshot(Guid SlotId, long Version, Guid ParkId, string VehicleType, bool IsActive);
