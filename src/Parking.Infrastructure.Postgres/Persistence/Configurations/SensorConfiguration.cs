using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Sensors;
using Parking.Domain.Slots;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class SensorConfiguration : IEntityTypeConfiguration<Sensor>
{
    public void Configure(EntityTypeBuilder<Sensor> builder)
    {
        builder.ToTable("sensors", Schemas.Core);
        builder.HasKey(sensor => sensor.Id);
        builder.Property(sensor => sensor.Id).ValueGeneratedNever();
        builder.Property(sensor => sensor.Model).HasMaxLength(64);
        builder.Property(sensor => sensor.Firmware).HasMaxLength(64);
        builder.Property(sensor => sensor.Status).HasConversion<string>().HasMaxLength(16);
        builder.HasOne<ParkingSlot>().WithMany().HasForeignKey(sensor => sensor.SlotId).OnDelete(DeleteBehavior.Restrict);
        // At most one active sensor per slot (spec section 5).
        builder.HasIndex(sensor => sensor.SlotId)
            .IsUnique()
            .HasFilter("status = 'Active'")
            .HasDatabaseName(ConstraintNames.SensorActiveSlot);
        builder.HasXminConcurrencyToken();
    }
}
