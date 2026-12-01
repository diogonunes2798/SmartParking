namespace Parking.Application.Ingestion;

/// <summary>
/// A sensor event enriched with the slot's park and zone (Q11) and the reception instant.
/// Stored events are immutable (mongodb.md).
/// </summary>
public sealed record OccupancyEvent(
    Guid EventId,
    Guid SensorId,
    Guid SlotId,
    Guid ParkId,
    Guid ZoneId,
    string Type,
    DateTimeOffset OccurredAt,
    DateTimeOffset ReceivedAt,
    string? SensorType,
    string? MetadataJson);
