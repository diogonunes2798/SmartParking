namespace Parking.Application.Rebuild;

/// <summary>The source of truth of the configuration, for the rebuild (spec section 7.3).</summary>
public interface IAvailabilityConfigurationSource
{
    Task<IReadOnlyList<ParkSnapshot>> ListParksAsync(CancellationToken cancellationToken);

    /// <summary>Every slot, active or not.</summary>
    Task<IReadOnlyList<SlotSnapshot>> ListSlotsAsync(CancellationToken cancellationToken);
}
