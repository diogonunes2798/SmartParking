using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Configurations;

/// <summary>The indexes mirror those of variant H's occupancy_events (mongodb.md), without the pending one.</summary>
internal sealed class OccupancyEventRowConfiguration : IEntityTypeConfiguration<OccupancyEventRow>
{
    public void Configure(EntityTypeBuilder<OccupancyEventRow> builder)
    {
        builder.ToTable("occupancy_events", MonolithicSchema.Name, table =>
            table.HasCheckConstraint("ck_occupancy_events_type", "type IN ('free', 'occupied')"));
        builder.HasKey(row => row.EventId);
        builder.Property(row => row.EventId).ValueGeneratedNever();
        // json, not jsonb: it keeps the text as sent, so it takes what variant H takes, an escaped NUL included (47a).
        builder.Property(row => row.Metadata).HasColumnType("json");
        builder.HasIndex(row => new { row.SlotId, row.OccurredAt }).IsDescending(false, true).HasDatabaseName("ix_occupancy_events_slot_occurred");
        builder.HasIndex(row => row.ReceivedAt).HasDatabaseName("ix_occupancy_events_received");
        builder.HasIndex(row => new { row.ParkId, row.OccurredAt }).HasDatabaseName("ix_occupancy_events_park_occurred");
    }
}
