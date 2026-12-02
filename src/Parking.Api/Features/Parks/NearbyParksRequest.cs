using Parking.Application.Availability;

namespace Parking.Api.Features.Parks;

/// <summary>
/// Query of GET /parks/nearby (spec section 8; F4-NEARBY). Nullable so a missing value is a
/// validation error; <see cref="Sort"/> is <c>distance</c> (the default) or <c>availability</c>.
/// </summary>
internal sealed record NearbyParksRequest(double? Lat, double? Lon, double? RadiusM, string? Sort)
{
    public const string ByDistance = "distance";
    public const string ByAvailability = "availability";

    public NearbySort ToSort() => Sort == ByAvailability ? NearbySort.Availability : NearbySort.Distance;
}
