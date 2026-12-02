using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

/// <summary>
/// <c>core.sessions</c>: <c>xmin</c> as concurrency token and one open session per slot and
/// per vehicle (spec section 6.1).
/// </summary>
internal sealed class ParkingSessionConfiguration : IEntityTypeConfiguration<ParkingSession>
{
    public void Configure(EntityTypeBuilder<ParkingSession> builder)
    {
        builder.ToTable("sessions", Schemas.Core);
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedNever();
        builder.Property(session => session.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(session => session.Amount).HasPrecision(12, 2);
        builder.Property(session => session.VehicleType).HasConversion<string>().HasMaxLength(16);
        builder.HasOne<ParkingSlot>().WithMany().HasForeignKey(session => session.SlotId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(session => session.VehicleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(session => session.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Tariff>().WithMany().HasForeignKey(session => session.TariffId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(session => session.SlotId)
            .IsUnique()
            .HasFilter("status = 'Open'")
            .HasDatabaseName(ConstraintNames.SessionOpenSlot);
        builder.HasIndex(session => session.VehicleId)
            .IsUnique()
            .HasFilter("status = 'Open'")
            .HasDatabaseName(ConstraintNames.SessionOpenVehicle);
        builder.HasXminConcurrencyToken();
    }
}
