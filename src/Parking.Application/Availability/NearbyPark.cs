using Parking.Domain.Common;

namespace Parking.Application.Availability;

/// <summary>A park around a position, with its distance and free slots by vehicle type (RF-04).</summary>
public sealed record NearbyPark(Guid ParkId, string Name, double DistanceMetres, IReadOnlyDictionary<VehicleType, long> Free, long Total);
