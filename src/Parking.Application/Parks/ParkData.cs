using Parking.Domain.Parks;

namespace Parking.Application.Parks;

/// <summary>The writable attributes of a park, as POST and PUT send them.</summary>
public sealed record ParkData(
    string Name,
    double Latitude,
    double Longitude,
    int Capacity,
    ParkType Type,
    Guid OperatorId,
    Guid ZoneId);
