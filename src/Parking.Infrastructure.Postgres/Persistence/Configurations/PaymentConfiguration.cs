using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Sessions;
using Parking.Domain.Users;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", Schemas.Core);
        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.Id).ValueGeneratedNever();
        builder.Property(payment => payment.Amount).HasPrecision(12, 2);
        builder.HasOne<ParkingSession>().WithMany().HasForeignKey(payment => payment.SessionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentMethod>().WithMany().HasForeignKey(payment => payment.PaymentMethodId).OnDelete(DeleteBehavior.Restrict);
        // One payment per session (spec section 5): the second barrier against a double charge (B3).
        builder.HasIndex(payment => payment.SessionId).IsUnique().HasDatabaseName(ConstraintNames.PaymentSession);
    }
}
