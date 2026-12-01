namespace Parking.Simulator.Generation;

/// <summary>A slot and the sensor active on it.</summary>
internal sealed record SimulatedSlot(Guid SlotId, Guid SensorId);
