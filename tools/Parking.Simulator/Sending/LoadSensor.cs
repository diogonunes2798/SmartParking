namespace Parking.Simulator.Sending;

internal sealed record LoadSensor(Guid SlotId, Guid SensorId, string Type);
