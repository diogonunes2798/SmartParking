using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Infrastructure.Postgres.Persistence.Records;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox", Schemas.Messaging);
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedNever();
        builder.Property(message => message.Type).HasMaxLength(128);
        builder.Property(message => message.Payload).HasColumnType("jsonb");
        builder.Property(message => message.Attempts).HasDefaultValue(0);
        // The publisher scans only unpublished messages, oldest first.
        builder.HasIndex(message => message.OccurredAt)
            .HasFilter("published_at IS NULL")
            .HasDatabaseName("ix_outbox_unpublished");
    }
}
