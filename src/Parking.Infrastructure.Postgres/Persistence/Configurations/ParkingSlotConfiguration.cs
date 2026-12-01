using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Parks;
using Parking.Domain.Slots;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class ParkingSlotConfiguration : IEntityTypeConfiguration<ParkingSlot>
{
    public void Configure(EntityTypeBuilder<ParkingSlot> builder)
    {
        builder.ToTable("slots", Schemas.Core);
        builder.HasKey(slot => slot.Id);
        builder.Property(slot => slot.Id).ValueGeneratedNever();
        builder.Property(slot => slot.Code).HasMaxLength(32);
        builder.Property(slot => slot.VehicleType).HasConversion<string>().HasMaxLength(16);
        builder.HasOne<Park>().WithMany().HasForeignKey(slot => slot.ParkId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(slot => new { slot.ParkId, slot.Code }).IsUnique().HasDatabaseName(ConstraintNames.SlotParkCode);
        builder.HasXminConcurrencyToken();
    }
}
