using Parking.Domain.Sensors;

namespace Parking.Application.Sensors;

public sealed record SensorData(Guid SlotId, string Model, string Firmware, SensorStatus Status);
