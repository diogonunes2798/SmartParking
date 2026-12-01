namespace Parking.Application.Auditing;

/// <summary>
/// One audit entry. <paramref name="Details"/> is serialized to JSON and must hold only
/// identifiers and non-personal values (decision Q15).
/// </summary>
public sealed record AuditRecord(
    string Action,
    string EntityType,
    Guid EntityId,
    Guid? ActorId,
    DateTimeOffset OccurredAt,
    object Details);
