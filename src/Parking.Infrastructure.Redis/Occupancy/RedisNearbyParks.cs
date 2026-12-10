using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Availability;
using Parking.Domain.Common;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// <c>GEOSEARCH</c> over <c>geo:parks</c> (spec section 6.3), without a count limit, then each
/// park's free counters and name in one pipelined round trip. Redis takes longitude before latitude
/// and measures on a sphere from positions rounded to its geohash, so distances differ slightly from
/// an ellipsoid's (F4-NEARBY).
/// </summary>
internal sealed class RedisNearbyParks(
    [FromKeyedServices(RedisConnectionKeys.Reads)] RedisConnection connection, RedisAvailabilitySettings settings) : INearbyParks
{
    private const string GeoKey = "geo:parks";

    private static readonly VehicleType[] AllTypes = Enum.GetValues<VehicleType>();

    public async Task<IReadOnlyList<NearbyPark>?> FindAsync(
        double latitude, double longitude, double radiusMetres, CancellationToken cancellationToken)
    {
        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        var ready = db.KeyExistsAsync(settings.ReadyKey);
        var found = await db.GeoSearchAsync(
            GeoKey, longitude, latitude, new GeoSearchCircle(radiusMetres, GeoUnit.Meters),
            count: -1, demandClosest: true, order: null, options: GeoRadiusOptions.WithDistance).WaitAsync(cancellationToken);

        var reads = found.Select(async result =>
        {
            var id = Guid.Parse(result.Member.ToString());
            var free = db.HashGetAllAsync($"free:park:{id}");
            var name = db.HashGetAsync($"park:{id}", "name");
            var counts = RedisAvailabilityReadModel.Counts(await free, AllTypes);
            return new NearbyPark(id, (await name).ToString(), result.Distance ?? 0, counts, counts.Values.Sum());
        }).ToList();
        var parks = await Task.WhenAll(reads).WaitAsync(cancellationToken);

        return await ready.WaitAsync(cancellationToken) ? parks : null;
    }
}
