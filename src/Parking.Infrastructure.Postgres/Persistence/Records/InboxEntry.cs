namespace Parking.Infrastructure.Postgres.Persistence.Records;

/// <summary>A row of <c>messaging.inbox</c>: one per consumer and message, for idempotent consumers.</summary>
internal sealed class InboxEntry
{
    public required string Consumer { get; init; }

    public Guid MessageId { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }

    /// <summary>The instant of the latest stream copy recorded; null on rows older than the column (F4-LIFE).</summary>
    public long? StreamMs { get; init; }
}
