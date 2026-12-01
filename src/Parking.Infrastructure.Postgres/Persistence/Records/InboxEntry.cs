namespace Parking.Infrastructure.Postgres.Persistence.Records;

/// <summary>A row of <c>messaging.inbox</c>: one per consumer and message, for idempotent consumers.</summary>
internal sealed class InboxEntry
{
    public required string Consumer { get; init; }

    public Guid MessageId { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}
