namespace Parking.Application.Ingestion;

/// <summary>The configuration store the enrichment map is loaded from (Q11).</summary>
public interface ITopologySource
{
    Task<IReadOnlyList<SlotPlacement>> LoadAllAsync(CancellationToken cancellationToken);

    Task<PlacementLookup> FindAsync(Guid slotId, CancellationToken cancellationToken);
}
