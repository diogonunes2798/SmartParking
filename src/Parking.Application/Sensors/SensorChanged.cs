using Parking.Application.Messaging;
using Parking.Domain.Sensors;

namespace Parking.Application.Sensors;

/// <summary>The full state of a sensor after a change (decision F2-EVENTS); feeds the active sensor map (Q11).</summary>
public sealed record SensorChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SensorId,
    Guid SlotId,
    string Model,
    string Firmware,
    SensorStatus Status,
    long Version) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "sensors.changed";

    public static SensorChanged From(Sensor sensor, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, sensor.Id, sensor.SlotId, sensor.Model, sensor.Firmware, sensor.Status, sensor.Version);
}
