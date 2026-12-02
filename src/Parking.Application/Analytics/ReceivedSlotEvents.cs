namespace Parking.Application.Analytics;

/// <summary>
/// The events of one slot received since an instant: the earliest <c>occurredAt</c> among them, and
/// how many of those first seen now are older than the archived boundary.
/// </summary>
public sealed record ReceivedSlotEvents(Guid SlotId, DateTimeOffset EarliestOccurredAt, long BeforeBoundary);
