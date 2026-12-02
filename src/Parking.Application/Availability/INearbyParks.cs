namespace Parking.Application.Availability;

/// <summary>
/// The parks within a radius of a position, from the geography and the availability state (spec
/// section 8; F4-NEARBY). Not cached, like every read of availability (performance.md). The order of
/// the result is unspecified: <see cref="NearbyOrder"/> sorts it, the same way in every variant.
/// </summary>
public interface INearbyParks
{
    /// <summary>Null while the state is not ready (F4-D7).</summary>
    Task<IReadOnlyList<NearbyPark>?> FindAsync(double latitude, double longitude, double radiusMetres, CancellationToken cancellationToken);
}
