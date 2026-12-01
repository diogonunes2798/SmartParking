using Parking.Application.Sensors;
using Parking.Domain.Sensors;

namespace Parking.Api.Features.Sensors;

/// <summary>Body of PUT /sensors/{id}.</summary>
internal sealed record UpdateSensorRequest(Guid SlotId, string Model, string Firmware, SensorStatus Status)
{
    public SensorData ToData() => new(SlotId, Model, Firmware, Status);
}
