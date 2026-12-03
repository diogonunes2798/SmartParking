namespace Parking.Simulator.Expected;

/// <summary>A slot as configured when the aggregation runs and when its sessions open.</summary>
internal sealed record ExpectedSlot(Guid SlotId, Guid ParkId, Guid ZoneId, string VehicleType, bool Active);
