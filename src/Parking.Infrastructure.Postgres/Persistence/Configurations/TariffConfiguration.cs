using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Tariffs;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

/// <summary>
/// <c>core.tariffs</c>. The exclusion constraint against overlapping versions of a zone
/// (<see cref="ConstraintNames.TariffZonePeriod"/>) is created by the migration in SQL.
/// </summary>
internal sealed class TariffConfiguration : IEntityTypeConfiguration<Tariff>
{
    public void Configure(EntityTypeBuilder<Tariff> builder)
    {
        builder.ToTable("tariffs", Schemas.Core);
        builder.HasKey(tariff => tariff.Id);
        builder.Property(tariff => tariff.Id).ValueGeneratedNever();
        builder.Property(tariff => tariff.PricePerHour).HasPrecision(10, 4);
        builder.Property(tariff => tariff.MinimumPerPeriod).HasPrecision(10, 4);
        builder.Property(tariff => tariff.MaximumPerPeriod).HasPrecision(10, 4);
        builder.HasXminConcurrencyToken();
    }
}
