using Parking.Domain.Common;

namespace Parking.Application.Analytics;

/// <summary>
/// One slot in one UTC hour (Q12, F4-D5): the milliseconds it was occupied and available and the
/// number of state changes. <see cref="CanCreate"/> is false for an inactive slot, whose existing
/// rows may be recomputed but which gets no new ones.
/// </summary>
public sealed record OccupancyHour(
    DateTimeOffset PeriodStart,
    Guid SlotId,
    Guid ParkId,
    Guid ZoneId,
    VehicleType VehicleType,
    long OccupiedMilliseconds,
    long AvailableMilliseconds,
    int Transitions,
    bool CanCreate);
