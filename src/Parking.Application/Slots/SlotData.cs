using Parking.Domain.Common;

namespace Parking.Application.Slots;

public sealed record SlotData(Guid ParkId, string Code, VehicleType VehicleType, bool IsActive);
