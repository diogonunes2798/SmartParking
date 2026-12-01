using System.Collections.Immutable;

namespace Parking.Application.Ingestion;

/// <summary>
/// The in-memory enrichment map of Q11 (slot to park and zone; active sensor of each slot),
/// shared by every request. It is configuration, not occupancy state, so performance.md's
/// no-cache rule does not apply. A full reload replaces it periodically; a slot that is
/// missing, or whose sensor does not match, is looked up in the configuration store before the
/// event is rejected, so a slot created moments ago is recognised at once (F3-D3, decision 6a:
/// no negative cache).
/// </summary>
public sealed class IngestionTopology(ITopologySource source)
{
    private ImmutableDictionary<Guid, SlotPlacement> placements = ImmutableDictionary<Guid, SlotPlacement>.Empty;

    public int Count => Volatile.Read(ref placements).Count;

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var loaded = await source.LoadAllAsync(cancellationToken);
        Volatile.Write(ref placements, loaded.ToImmutableDictionary(placement => placement.SlotId));
    }

    public async Task<(TopologyResolution Resolution, SlotPlacement? Placement)> ResolveAsync(
        Guid slotId, Guid sensorId, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref placements).TryGetValue(slotId, out var known) && known.ActiveSensorId == sensorId)
        {
            return (TopologyResolution.Found, known);
        }

        var lookup = await source.FindAsync(slotId, cancellationToken);
        if (!lookup.Available)
        {
            return (TopologyResolution.Unavailable, null);
        }

        if (lookup.Placement is not { } current)
        {
            ImmutableInterlocked.TryRemove(ref placements, slotId, out _);
            return (TopologyResolution.UnknownSlot, null);
        }

        ImmutableInterlocked.AddOrUpdate(ref placements, slotId, current, (_, _) => current);
        return current.ActiveSensorId == sensorId
            ? (TopologyResolution.Found, current)
            : (TopologyResolution.SensorNotActive, null);
    }
}
