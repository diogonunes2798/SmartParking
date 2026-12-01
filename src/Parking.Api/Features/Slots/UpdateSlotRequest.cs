using Parking.Application.Slots;
using Parking.Domain.Common;

namespace Parking.Api.Features.Slots;

/// <summary>Body of PUT /slots/{id}.</summary>
internal sealed record UpdateSlotRequest(Guid ParkId, string Code, VehicleType VehicleType, bool IsActive)
{
    public SlotData ToData() => new(ParkId, Code, VehicleType, IsActive);
}
