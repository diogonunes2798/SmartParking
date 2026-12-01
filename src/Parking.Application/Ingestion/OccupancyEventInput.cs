namespace Parking.Application.Ingestion;

/// <summary>
/// A validated sensor event as sent by the sensor. <see cref="OccurredAt"/> is UTC with
/// millisecond precision; <see cref="MetadataJson"/> is a JSON object or null.
/// </summary>
public sealed record OccupancyEventInput(
    Guid EventId, Guid SensorId, Guid SlotId, string Type, DateTimeOffset OccurredAt, string? SensorType, string? MetadataJson);
