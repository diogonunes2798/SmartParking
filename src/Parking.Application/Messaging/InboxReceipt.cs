namespace Parking.Application.Messaging;

/// <summary>A message a consumer handled and the instant (ms) of the stream entry it was read from.</summary>
public sealed record InboxReceipt(Guid MessageId, long StreamMs);
