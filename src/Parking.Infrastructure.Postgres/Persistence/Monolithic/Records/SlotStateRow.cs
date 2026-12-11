namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

/// <summary>ingest.slot_state (V-PG): the latest event of each slot. A slot without a row is free.</summary>
internal sealed class SlotStateRow
{
    public Guid SlotId { get; set; }

    public required string State { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public Guid EventId { get; set; }
}
