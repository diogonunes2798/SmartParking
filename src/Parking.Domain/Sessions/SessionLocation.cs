using Parking.Domain.Common;

namespace Parking.Domain.Sessions;

/// <summary>
/// Where a session takes place, fixed when it opens like its tariff (decisions F4-D4, F4-D11):
/// the slot's park, that park's zone and the slot's vehicle type. Revenue is attributed to these,
/// whatever happens to the slot or the park while the session is open (B4).
/// </summary>
public sealed record SessionLocation(Guid ParkId, Guid ZoneId, VehicleType VehicleType);
