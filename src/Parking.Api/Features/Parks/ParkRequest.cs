using Parking.Application.Parks;
using Parking.Domain.Parks;

namespace Parking.Api.Features.Parks;

/// <summary>Body of POST and PUT /parks.</summary>
internal sealed record ParkRequest(
    string Name,
    double Latitude,
    double Longitude,
    int Capacity,
    ParkType Type,
    Guid OperatorId,
    Guid ZoneId)
{
    public ParkData ToData() => new(Name, Latitude, Longitude, Capacity, Type, OperatorId, ZoneId);
}
