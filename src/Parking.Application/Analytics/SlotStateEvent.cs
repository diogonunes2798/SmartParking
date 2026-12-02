namespace Parking.Application.Analytics;

/// <summary>What the aggregation needs from a stored occupancy event.</summary>
public sealed record SlotStateEvent(Guid SlotId, Guid EventId, bool Occupied, DateTimeOffset OccurredAt);
