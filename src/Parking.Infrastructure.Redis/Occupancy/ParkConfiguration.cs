namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>The part of <c>parks.changed</c> kept in Redis: the park hash, its operator set and its position (F3-LUA, decision 1a).</summary>
internal sealed record ParkConfiguration(
    Guid ParkId, long Version, Guid ZoneId, Guid OperatorId, string Name, int Capacity, string Type, double Latitude, double Longitude);
