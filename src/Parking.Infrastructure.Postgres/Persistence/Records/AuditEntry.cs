namespace Parking.Infrastructure.Postgres.Persistence.Records;

/// <summary>A row of the append-only <c>audit.entries</c>. Identifiers only, no personal data (Q15).</summary>
internal sealed class AuditEntry
{
    public Guid Id { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public Guid? ActorId { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public Guid EntityId { get; init; }

    public required string Data { get; init; }
}
