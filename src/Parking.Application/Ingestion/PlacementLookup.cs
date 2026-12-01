namespace Parking.Application.Ingestion;

/// <summary>
/// Result of looking up one slot in the configuration store. <see cref="Available"/> is false
/// when the store could not answer (F3-D3: the event gets 503, not a rejection).
/// </summary>
public sealed record PlacementLookup(bool Available, SlotPlacement? Placement)
{
    public static PlacementLookup Unavailable { get; } = new(false, null);

    public static PlacementLookup Found(SlotPlacement? placement) => new(true, placement);
}
