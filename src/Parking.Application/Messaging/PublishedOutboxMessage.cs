namespace Parking.Application.Messaging;

/// <summary>A published outbox message and the instant it was published, the reconciler's paging key with the id.</summary>
public sealed record PublishedOutboxMessage(OutboxEnvelope Message, DateTimeOffset PublishedAt);
