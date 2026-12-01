using Parking.Application.Common;
using Parking.Application.Parks;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;

namespace Parking.Application.Slots;

/// <summary>
/// Changes a slot, including moving it to another park or deactivating it. Open sessions
/// keep their slot and tariff (decision F2-B4).
/// </summary>
public sealed class UpdateSlot(IParkRepository parks, ISlotRepository slots, ConfigurationChange change, TimeProvider clock)
{
    public async Task<Result<ParkingSlot>> HandleAsync(Guid id, SlotData data, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (await slots.GetForUpdateAsync(id, cancellationToken) is not { } slot)
        {
            return Result.Failure<ParkingSlot>(ApplicationErrors.NotFound(nameof(ParkingSlot), id));
        }

        if (await parks.GetAsync(data.ParkId, cancellationToken) is not { } park)
        {
            return Result.Failure<ParkingSlot>(ApplicationErrors.NotFound(nameof(Park), data.ParkId));
        }

        slot.Update(data.ParkId, data.Code, data.VehicleType, data.IsActive);

        var changed = SlotChanged.From(slot, park.ZoneId, clock.GetUtcNow());
        return await change.CommitAsync(slot, "updated", nameof(ParkingSlot), slot.Id, actorId, changed, cancellationToken);
    }
}
