using Parking.Domain.Parks;

namespace Parking.Api.Features.Parks;

internal sealed record ParkResponse(
    Guid Id,
    string Name,
    double Latitude,
    double Longitude,
    int Capacity,
    ParkType Type,
    Guid OperatorId,
    Guid ZoneId,
    long Version)
{
    public static ParkResponse From(Park park) => new(
        park.Id, park.Name, park.Location.Latitude, park.Location.Longitude, park.Capacity,
        park.Type, park.OperatorId, park.ZoneId, park.Version);
}
