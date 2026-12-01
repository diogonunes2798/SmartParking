using Parking.Application.Common;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Sensors;
using Parking.Domain.Slots;

namespace Parking.Application.Sensors;

public sealed class UpdateSensor(ISlotRepository slots, ISensorRepository sensors, ConfigurationChange change, TimeProvider clock)
{
    public async Task<Result<Sensor>> HandleAsync(Guid id, SensorData data, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (await sensors.GetForUpdateAsync(id, cancellationToken) is not { } sensor)
        {
            return Result.Failure<Sensor>(ApplicationErrors.NotFound(nameof(Sensor), id));
        }

        if (await slots.GetAsync(data.SlotId, cancellationToken) is null)
        {
            return Result.Failure<Sensor>(ApplicationErrors.NotFound(nameof(ParkingSlot), data.SlotId));
        }

        sensor.Update(data.SlotId, data.Model, data.Firmware, data.Status);

        return await change.CommitAsync(sensor, "updated", nameof(Sensor), sensor.Id, actorId, SensorChanged.From(sensor, clock.GetUtcNow()), cancellationToken);
    }
}
