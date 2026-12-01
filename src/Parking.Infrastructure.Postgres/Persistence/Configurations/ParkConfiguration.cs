using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Parks;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

/// <summary>
/// <c>core.parks</c>. The PostGIS <c>location</c> column is generated from latitude and
/// longitude by the migration and is not part of the model (no NetTopologySuite in Domain).
/// </summary>
internal sealed class ParkConfiguration : IEntityTypeConfiguration<Park>
{
    public void Configure(EntityTypeBuilder<Park> builder)
    {
        builder.ToTable("parks", Schemas.Core);
        builder.HasKey(park => park.Id);
        builder.Property(park => park.Id).ValueGeneratedNever();
        builder.Property(park => park.Name).HasMaxLength(200);
        builder.Property(park => park.Type).HasConversion<string>().HasMaxLength(16);
        builder.ComplexProperty(park => park.Location, location =>
        {
            location.Property(l => l.Latitude).HasColumnName("latitude");
            location.Property(l => l.Longitude).HasColumnName("longitude");
        });
        builder.HasIndex(park => park.ZoneId);
        builder.HasIndex(park => park.OperatorId);
        builder.HasXminConcurrencyToken();
    }
}
