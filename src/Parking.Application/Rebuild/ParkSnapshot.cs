namespace Parking.Application.Rebuild;

/// <summary>A park's configuration as the availability state keeps it, with the entity's version.</summary>
public sealed record ParkSnapshot(
    Guid ParkId, long Version, Guid ZoneId, Guid OperatorId, string Name, int Capacity, string Type, double Latitude, double Longitude);
