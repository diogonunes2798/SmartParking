namespace Parking.Simulator.Generation;

/// <summary>
/// The state a slot must reach once every delivery is applied. A slot without events is free,
/// with no event (spec section 7.3).
/// </summary>
internal sealed record ExpectedSlotState(Guid SlotId, string State, Guid? EventId, DateTimeOffset? OccurredAt);
