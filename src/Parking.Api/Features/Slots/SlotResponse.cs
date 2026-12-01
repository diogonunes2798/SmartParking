using Parking.Domain.Common;
using Parking.Domain.Slots;

namespace Parking.Api.Features.Slots;

internal sealed record SlotResponse(Guid Id, Guid ParkId, string Code, VehicleType VehicleType, bool IsActive, long Version)
{
    public static SlotResponse From(ParkingSlot slot) =>
        new(slot.Id, slot.ParkId, slot.Code, slot.VehicleType, slot.IsActive, slot.Version);
}
