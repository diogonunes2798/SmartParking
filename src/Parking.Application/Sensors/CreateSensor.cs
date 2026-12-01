using Parking.Application.Common;
using Parking.Application.Slots;
using Parking.Domain.Common;
using Parking.Domain.Sensors;
using Parking.Domain.Slots;

namespace Parking.Application.Sensors;

/// <summary>Installs an active sensor; a second active sensor on the slot answers sensors.slot-has-active-sensor.</summary>
public sealed class CreateSensor(ISlotRepository slots, ISensorRepository sensors, ConfigurationChange change, TimeProvider clock)
{
    public async Task<Result<Sensor>> HandleAsync(Guid slotId, string model, string firmware, Guid? actorId, CancellationToken cancellationToken)
    {
        if (await slots.GetAsync(slotId, cancellationToken) is null)
        {
            return Result.Failure<Sensor>(ApplicationErrors.NotFound(nameof(ParkingSlot), slotId));
        }

        var sensor = Sensor.Create(slotId, model, firmware);
        sensors.Add(sensor);

        return await change.CommitAsync(sensor, "created", nameof(Sensor), sensor.Id, actorId, SensorChanged.From(sensor, clock.GetUtcNow()), cancellationToken);
    }
}
