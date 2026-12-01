using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Parking.Infrastructure.Postgres.Persistence;

internal static class ModelBuilderExtensions
{
    /// <summary>
    /// Maps PostgreSQL's <c>xmin</c> system column as a shadow optimistic concurrency token
    /// (spec section 6.1), keeping it out of the domain. Migrations create no column for it.
    /// </summary>
    public static void HasXminConcurrencyToken<T>(this EntityTypeBuilder<T> builder)
        where T : class =>
        builder.Property<uint>(Xmin.PropertyName).IsRowVersion();
}
