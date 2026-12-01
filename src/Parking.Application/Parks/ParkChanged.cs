using Parking.Application.Messaging;
using Parking.Domain.Parks;

namespace Parking.Application.Parks;

/// <summary>
/// The full state of a park after a change (decision F2-EVENTS). Consumers apply it only
/// when <see cref="Version"/> is newer than what they hold (Q14).
/// </summary>
public sealed record ParkChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid ParkId,
    string Name,
    double Latitude,
    double Longitude,
    int Capacity,
    ParkType ParkType,
    Guid OperatorId,
    Guid ZoneId,
    long Version) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "parks.changed";

    public static ParkChanged From(Park park, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, park.Id, park.Name, park.Location.Latitude, park.Location.Longitude,
        park.Capacity, park.Type, park.OperatorId, park.ZoneId, park.Version);
}
