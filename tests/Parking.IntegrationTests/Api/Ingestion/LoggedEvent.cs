namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>A stored occupancy event, with the fields every variant keeps.</summary>
public sealed record LoggedEvent(
    Guid SensorId,
    Guid SlotId,
    Guid ParkId,
    Guid ZoneId,
    string Type,
    DateTime OccurredAt,
    DateTime ReceivedAt,
    string? SensorType,
    string? MetadataJson);
