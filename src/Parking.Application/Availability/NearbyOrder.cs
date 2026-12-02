namespace Parking.Application.Availability;

/// <summary>
/// The order of RF-04 (F4-NEARBY): by distance, or by total free slots (most first) and then
/// distance; the park id settles ties.
/// </summary>
public static class NearbyOrder
{
    public static IReadOnlyList<NearbyPark> Sort(IEnumerable<NearbyPark> parks, NearbySort sort)
    {
        var byFree = sort == NearbySort.Availability
            ? parks.OrderByDescending(park => park.Total).ThenBy(park => park.DistanceMetres)
            : parks.OrderBy(park => park.DistanceMetres);
        return [.. byFree.ThenBy(park => park.ParkId)];
    }
}
