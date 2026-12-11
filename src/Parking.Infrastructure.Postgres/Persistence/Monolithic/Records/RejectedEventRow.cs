namespace Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

/// <summary>ingest.rejected_events (V-PG). The body is bytes: what a sender sent may hold a NUL, which text cannot.</summary>
internal sealed class RejectedEventRow
{
    public Guid Id { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    public required string Code { get; set; }

    public required string Errors { get; set; }

    public required byte[] Body { get; set; }

    public long BodyLength { get; set; }

    public bool Truncated { get; set; }

    /// <summary>On the real clock, as the TTL of variant H (F3-D8).</summary>
    public DateTimeOffset ExpireAt { get; set; }
}
