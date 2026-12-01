namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>A sensor event as the script needs it: <c>occurredAt</c> in Unix milliseconds (F3-ING).</summary>
internal sealed record OccupancyChange(Guid SlotId, Guid EventId, string Type, long OccurredAtMs);
