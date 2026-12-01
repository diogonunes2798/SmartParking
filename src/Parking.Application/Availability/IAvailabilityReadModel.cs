namespace Parking.Application.Availability;

/// <summary>
/// The availability read model (spec section 6.3). It reads the state directly: no cache of any
/// kind sits over availability or occupancy, in any variant (performance.md).
/// </summary>
public interface IAvailabilityReadModel
{
    /// <summary>
    /// The counts, or null while the state is not ready (section 7.3: <c>state:ready</c> is missing
    /// after a lost Redis, until the rebuild). A park, zone or operator with no slots is not an
    /// error: it has zero free slots.
    /// </summary>
    Task<AvailabilitySnapshot?> GetAsync(AvailabilityQuery query, CancellationToken cancellationToken);
}
