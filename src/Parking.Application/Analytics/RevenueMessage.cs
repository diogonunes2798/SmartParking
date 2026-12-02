namespace Parking.Application.Analytics;

/// <summary>
/// A message the revenue consumer handled; <see cref="Revenue"/> is null when it adds nothing.
/// <see cref="StreamMs"/> is the instant of the stream entry it was read from (inbox retention).
/// </summary>
public sealed record RevenueMessage(Guid MessageId, RevenueEntry? Revenue, long StreamMs);
