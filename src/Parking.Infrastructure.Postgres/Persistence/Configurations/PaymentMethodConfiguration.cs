using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Domain.Users;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class PaymentMethodConfiguration : IEntityTypeConfiguration<PaymentMethod>
{
    public void Configure(EntityTypeBuilder<PaymentMethod> builder)
    {
        builder.ToTable("payment_methods", Schemas.Core);
        builder.HasKey(method => method.Id);
        builder.Property(method => method.Id).ValueGeneratedNever();
        builder.Property(method => method.Type).HasConversion<string>().HasMaxLength(16);
        builder.Property(method => method.Token).HasMaxLength(128);
        builder.HasOne<User>().WithMany().HasForeignKey(method => method.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
