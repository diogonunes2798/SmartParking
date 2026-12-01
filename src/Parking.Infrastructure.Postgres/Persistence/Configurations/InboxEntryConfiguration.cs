using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Parking.Infrastructure.Postgres.Persistence.Records;

namespace Parking.Infrastructure.Postgres.Persistence.Configurations;

internal sealed class InboxEntryConfiguration : IEntityTypeConfiguration<InboxEntry>
{
    public void Configure(EntityTypeBuilder<InboxEntry> builder)
    {
        builder.ToTable("inbox", Schemas.Messaging);
        builder.HasKey(entry => new { entry.Consumer, entry.MessageId });
        builder.Property(entry => entry.Consumer).HasMaxLength(64);
    }
}
