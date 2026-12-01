namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// The part of <c>slots.changed</c> the counters need (Q14). The event's zone is not used: the
/// slot's zone is its park's current zone (F3-D6).
/// </summary>
internal sealed record SlotConfiguration(Guid SlotId, long Version, Guid ParkId, string VehicleType, bool IsActive);
