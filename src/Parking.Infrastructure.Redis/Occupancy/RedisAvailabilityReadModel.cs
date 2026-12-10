using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Availability;
using Parking.Domain.Common;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// Reads the free counters kept by the Lua script (F3-LUA): <c>free:park:{id}</c> and
/// <c>free:zone:{id}</c> hold the free slots by vehicle type; an operator's parks come from
/// <c>parks:operator:{id}</c>. The reads go out together (one pipelined round trip, plus one for the
/// operator's park list) and nothing is cached. A field that is not a vehicle type is ignored; a
/// negative value would break the script's invariant and is never reported as such.
/// </summary>
internal sealed class RedisAvailabilityReadModel(
    [FromKeyedServices(RedisConnectionKeys.Reads)] RedisConnection connection, RedisAvailabilitySettings settings) : IAvailabilityReadModel
{
    private static readonly VehicleType[] AllTypes = Enum.GetValues<VehicleType>();

    public async Task<AvailabilitySnapshot?> GetAsync(AvailabilityQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        var ready = db.KeyExistsAsync(settings.ReadyKey);
        var types = query.VehicleType is { } only ? [only] : AllTypes;

        AvailabilitySnapshot snapshot;
        switch (query.Scope)
        {
            case AvailabilityScope.Park:
            case AvailabilityScope.Zone:
                {
                    var key = $"free:{(query.Scope == AvailabilityScope.Park ? "park" : "zone")}:{query.Id}";
                    var counts = Counts(await db.HashGetAllAsync(key).WaitAsync(cancellationToken), types);
                    snapshot = new AvailabilitySnapshot(query.Scope, query.Id, counts, counts.Values.Sum(), null);
                    break;
                }

            default:
                {
                    var parkIds = (await db.SetMembersAsync($"parks:operator:{query.Id}").WaitAsync(cancellationToken))
                        .Select(member => Guid.Parse(member.ToString()))
                        .Order()
                        .ToList();
                    var hashes = await Task.WhenAll(parkIds.Select(id => db.HashGetAllAsync($"free:park:{id}"))).WaitAsync(cancellationToken);
                    var parks = parkIds.Select((id, index) =>
                    {
                        var counts = Counts(hashes[index], types);
                        return new ParkAvailability(id, counts, counts.Values.Sum());
                    }).ToList();
                    var total = types.ToDictionary(type => type, type => parks.Sum(park => park.Free[type]));
                    snapshot = new AvailabilitySnapshot(query.Scope, query.Id, total, total.Values.Sum(), parks);
                    break;
                }
        }

        return await ready.WaitAsync(cancellationToken) ? snapshot : null;
    }

    internal static Dictionary<VehicleType, long> Counts(HashEntry[] entries, VehicleType[] types)
    {
        var byName = entries.ToDictionary(entry => entry.Name.ToString(), entry => (long)entry.Value, StringComparer.Ordinal);
        return types.ToDictionary(type => type, type => byName.GetValueOrDefault(type.ToString()));
    }
}
