using Parking.Application.Slots;
using Parking.Domain.Common;

namespace Parking.Api.Features.Slots;

/// <summary>Body of POST /slots. A new slot starts active.</summary>
internal sealed record CreateSlotRequest(Guid ParkId, string Code, VehicleType VehicleType)
{
    public SlotData ToData() => new(ParkId, Code, VehicleType, IsActive: true);
}
