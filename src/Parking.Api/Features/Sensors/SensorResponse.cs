using Parking.Domain.Sensors;

namespace Parking.Api.Features.Sensors;

internal sealed record SensorResponse(Guid Id, Guid SlotId, string Model, string Firmware, SensorStatus Status, long Version)
{
    public static SensorResponse From(Sensor sensor) =>
        new(sensor.Id, sensor.SlotId, sensor.Model, sensor.Firmware, sensor.Status, sensor.Version);
}
