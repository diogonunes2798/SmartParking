using Parking.Application.Availability;

namespace Parking.Api.Features.Parks;

internal sealed record NearbyParksResponse(IReadOnlyList<NearbyParkResponse> Parks)
{
    public static NearbyParksResponse From(IReadOnlyList<NearbyPark> parks) => new(
        [.. parks.Select(park => new NearbyParkResponse(
            park.ParkId, park.Name, (long)Math.Round(park.DistanceMetres, MidpointRounding.AwayFromZero), park.Free, park.Total))]);
}
