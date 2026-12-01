namespace Parking.Application.Messaging;

/// <summary>An outbox message as the publisher reads it: the serialized event and its delivery state.</summary>
public sealed record OutboxEnvelope(Guid Id, string Type, string Payload, DateTimeOffset OccurredAt, int Attempts);
