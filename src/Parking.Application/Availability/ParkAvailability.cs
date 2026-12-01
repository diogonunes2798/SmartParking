using Parking.Domain.Common;

namespace Parking.Application.Availability;

/// <summary>The free slots of one park by vehicle type, and their total.</summary>
public sealed record ParkAvailability(Guid ParkId, IReadOnlyDictionary<VehicleType, long> Free, long Total);
