namespace Parking.Application.Analytics;

/// <summary>A message the revenue consumer handled; <see cref="Revenue"/> is null when it adds nothing.</summary>
public sealed record RevenueMessage(Guid MessageId, RevenueEntry? Revenue);
