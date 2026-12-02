using Parking.Domain.Common;

namespace Parking.Api.Features.Parks;

/// <summary>One park of the answer; the distance in whole metres.</summary>
internal sealed record NearbyParkResponse(Guid ParkId, string Name, long DistanceM, IReadOnlyDictionary<VehicleType, long> Free, long Total);
