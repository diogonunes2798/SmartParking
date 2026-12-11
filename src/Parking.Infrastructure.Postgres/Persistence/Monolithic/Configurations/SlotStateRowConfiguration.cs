using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Configurations;

internal sealed class SlotStateRowConfiguration : IEntityTypeConfiguration<SlotStateRow>
{
    public void Configure(EntityTypeBuilder<SlotStateRow> builder)
    {
        builder.ToTable("slot_state", MonolithicSchema.Name, table =>
            table.HasCheckConstraint("ck_slot_state_state", "state IN ('free', 'occupied')"));
        builder.HasKey(row => row.SlotId);
        builder.Property(row => row.SlotId).ValueGeneratedNever();
    }
}
