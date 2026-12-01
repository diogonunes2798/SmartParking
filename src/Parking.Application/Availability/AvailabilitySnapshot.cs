using Parking.Domain.Common;

namespace Parking.Application.Availability;

/// <summary>
/// The answer to an <see cref="AvailabilityQuery"/>: free slots by vehicle type (every type, or only
/// the requested one) and their total. For an operator, <see cref="Parks"/> lists its parks.
/// </summary>
public sealed record AvailabilitySnapshot(
    AvailabilityScope Scope,
    Guid Id,
    IReadOnlyDictionary<VehicleType, long> Free,
    long Total,
    IReadOnlyList<ParkAvailability>? Parks);
