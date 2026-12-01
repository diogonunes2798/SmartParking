using Parking.Application.Common;
using Parking.Application.Parks;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;

namespace Parking.Application.Slots;

public sealed class CreateSlot(IParkRepository parks, ISlotRepository slots, ConfigurationChange change, TimeProvider clock)
{
    public async Task<Result<ParkingSlot>> HandleAsync(SlotData data, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (await parks.GetAsync(data.ParkId, cancellationToken) is not { } park)
        {
            return Result.Failure<ParkingSlot>(ApplicationErrors.NotFound(nameof(Park), data.ParkId));
        }

        // A new slot starts active; SlotData.IsActive applies to updates only.
        var slot = ParkingSlot.Create(data.ParkId, data.Code, data.VehicleType);
        slots.Add(slot);

        var changed = SlotChanged.From(slot, park.ZoneId, clock.GetUtcNow());
        return await change.CommitAsync(slot, "created", nameof(ParkingSlot), slot.Id, actorId, changed, cancellationToken);
    }
}
