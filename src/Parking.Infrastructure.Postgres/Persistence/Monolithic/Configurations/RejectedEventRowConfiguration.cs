using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Configurations;

internal sealed class RejectedEventRowConfiguration : IEntityTypeConfiguration<RejectedEventRow>
{
    public void Configure(EntityTypeBuilder<RejectedEventRow> builder)
    {
        builder.ToTable("rejected_events", MonolithicSchema.Name);
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Errors).HasColumnType("jsonb");
        builder.HasIndex(row => row.ExpireAt).HasDatabaseName("ix_rejected_events_expire");
    }
}
