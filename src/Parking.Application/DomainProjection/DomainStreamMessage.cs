namespace Parking.Application.DomainProjection;

/// <summary>A well-formed entry of the domain stream, as the outbox publisher wrote it (F2-PUBLISHER).</summary>
public sealed record DomainStreamMessage(string EntryId, Guid MessageId, string Type, string Payload, DateTimeOffset OccurredAt);
