using Parking.Application.Messaging;
using Parking.Domain.Common;
using Parking.Domain.Slots;

namespace Parking.Application.Slots;

/// <summary>
/// The full state of a slot after a change, with the zone of its park, so the availability
/// counters (spec section 6.3) and the enrichment map (Q11) need no lookup (decision F2-EVENTS).
/// </summary>
public sealed record SlotChanged(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid SlotId,
    Guid ParkId,
    Guid ZoneId,
    string Code,
    VehicleType VehicleType,
    bool IsActive,
    long Version) : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "slots.changed";

    public static SlotChanged From(ParkingSlot slot, Guid zoneId, DateTimeOffset occurredAt) => new(
        Guid.CreateVersion7(), occurredAt, slot.Id, slot.ParkId, zoneId, slot.Code, slot.VehicleType, slot.IsActive, slot.Version);
}
