using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Users;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.ToTable("vehicles", Schemas.Core);
        builder.HasKey(vehicle => vehicle.Id);
        builder.Property(vehicle => vehicle.Id).ValueGeneratedNever();
        builder.Property(vehicle => vehicle.Type).HasConversion<string>().HasMaxLength(16);
        builder.Property(vehicle => vehicle.PlateIndex).HasMaxLength(64);
        builder.HasIndex(vehicle => vehicle.PlateIndex);
        builder.HasOne<User>().WithMany().HasForeignKey(vehicle => vehicle.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
