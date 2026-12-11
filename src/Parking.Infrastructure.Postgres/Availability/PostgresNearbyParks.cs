using Npgsql;
using Parking.Application.Availability;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Postgres.Availability;

/// <summary>
/// V-PG: the parks within the radius, by PostGIS on <c>core.parks.location</c> (index
/// <c>ix_parks_location</c>), with their free slots counted in the same statement. Distances on a sphere,
/// as the Redis of variant H measures them.
/// </summary>
internal sealed class PostgresNearbyParks(NpgsqlDataSource dataSource) : INearbyParks
{
    private const string Sql =
        """
        WITH centre AS (SELECT ST_SetSRID(ST_MakePoint($1, $2), 4326)::geography AS point),
        near AS (
            SELECT p.id, p.name, ST_Distance(p.location, centre.point, false) AS distance
            FROM core.parks p, centre
            WHERE ST_DWithin(p.location, centre.point, $3, false))
        SELECT near.id, near.name, near.distance, s.vehicle_type,
            count(s.id) FILTER (WHERE s.is_active AND st.state IS DISTINCT FROM 'occupied')
        FROM near
        LEFT JOIN core.slots s ON s.park_id = near.id
        LEFT JOIN ingest.slot_state st ON st.slot_id = s.id
        GROUP BY near.id, near.name, near.distance, s.vehicle_type
        ORDER BY near.distance, near.id
        """;

    private static readonly VehicleType[] AllTypes = Enum.GetValues<VehicleType>();

    public async Task<IReadOnlyList<NearbyPark>?> FindAsync(
        double latitude, double longitude, double radiusMetres, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(Sql);
        command.Parameters.AddWithValue(longitude);
        command.Parameters.AddWithValue(latitude);
        command.Parameters.AddWithValue(radiusMetres);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var found = new List<(Guid Id, string Name, double Distance, Dictionary<VehicleType, long> Free)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetGuid(0);
            if (found.Count == 0 || found[^1].Id != id)
            {
                found.Add((id, reader.GetString(1), reader.GetDouble(2), AllTypes.ToDictionary(type => type, _ => 0L)));
            }

            // A park without slots has one row with no type.
            if (!await reader.IsDBNullAsync(3, cancellationToken))
            {
                found[^1].Free[Enum.Parse<VehicleType>(reader.GetString(3))] = reader.GetInt64(4);
            }
        }

        return [.. found.Select(park => new NearbyPark(park.Id, park.Name, park.Distance, park.Free, park.Free.Values.Sum()))];
    }
}
