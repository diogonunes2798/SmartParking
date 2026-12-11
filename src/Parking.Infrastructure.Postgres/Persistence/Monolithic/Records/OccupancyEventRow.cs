namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

/// <summary>ingest.occupancy_events (V-PG): an accepted event, never changed.</summary>
internal sealed class OccupancyEventRow
{
    public Guid EventId { get; set; }

    public Guid SensorId { get; set; }

    public Guid SlotId { get; set; }

    public Guid ParkId { get; set; }

    public Guid ZoneId { get; set; }

    public required string Type { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    public string? SensorType { get; set; }

    public string? Metadata { get; set; }
}
