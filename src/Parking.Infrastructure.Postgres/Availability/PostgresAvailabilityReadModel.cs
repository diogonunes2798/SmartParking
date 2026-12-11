using Npgsql;
using Parking.Application.Availability;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Postgres.Availability;

/// <summary>
/// V-PG (F6, decision 42a): counts the active slots that are free, from <c>core.slots</c> and
/// <c>ingest.slot_state</c>, at each read; there are no counters and nothing is cached (performance.md).
/// A slot without events is free, as in variant H. Indexes: <c>core.slots</c> by park (its unique
/// park and code), <c>core.parks</c> by zone and by operator, <c>ingest.slot_state</c> by its key.
/// There is nothing to rebuild, so the answer is never "not ready".
/// </summary>
internal sealed class PostgresAvailabilityReadModel(NpgsqlDataSource dataSource) : IAvailabilityReadModel
{
    private const string FreeSlots = "s.is_active AND st.state IS DISTINCT FROM 'occupied'";

    private const string ByParkSql =
        $"""
        SELECT s.vehicle_type, count(*) FROM core.slots s
        LEFT JOIN ingest.slot_state st ON st.slot_id = s.id
        WHERE s.park_id = $1 AND {FreeSlots}
        GROUP BY s.vehicle_type
        """;

    private const string ByZoneSql =
        $"""
        SELECT s.vehicle_type, count(*) FROM core.parks p
        JOIN core.slots s ON s.park_id = p.id
        LEFT JOIN ingest.slot_state st ON st.slot_id = s.id
        WHERE p.zone_id = $1 AND {FreeSlots}
        GROUP BY s.vehicle_type
        """;

    // Every park of the operator, one with no free slot too.
    private const string ByOperatorSql =
        $"""
        SELECT p.id, s.vehicle_type, count(s.id) FILTER (WHERE {FreeSlots})
        FROM core.parks p
        LEFT JOIN core.slots s ON s.park_id = p.id
        LEFT JOIN ingest.slot_state st ON st.slot_id = s.id
        WHERE p.operator_id = $1
        GROUP BY p.id, s.vehicle_type
        """;

    private static readonly VehicleType[] AllTypes = Enum.GetValues<VehicleType>();

    public async Task<AvailabilitySnapshot?> GetAsync(AvailabilityQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var types = query.VehicleType is { } only ? [only] : AllTypes;
        await using var command = dataSource.CreateCommand(query.Scope switch
        {
            AvailabilityScope.Park => ByParkSql,
            AvailabilityScope.Zone => ByZoneSql,
            _ => ByOperatorSql,
        });
        command.Parameters.AddWithValue(query.Id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (query.Scope != AvailabilityScope.Operator)
        {
            var counts = types.ToDictionary(type => type, _ => 0L);
            while (await reader.ReadAsync(cancellationToken))
            {
                var type = Enum.Parse<VehicleType>(reader.GetString(0));
                if (counts.ContainsKey(type))
                {
                    counts[type] = reader.GetInt64(1);
                }
            }

            return new AvailabilitySnapshot(query.Scope, query.Id, counts, counts.Values.Sum(), null);
        }

        var byPark = new Dictionary<Guid, Dictionary<VehicleType, long>>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var parkId = reader.GetGuid(0);
            if (!byPark.TryGetValue(parkId, out var counts))
            {
                byPark[parkId] = counts = types.ToDictionary(type => type, _ => 0L);
            }

            // A park without slots has one row with no type.
            if (!await reader.IsDBNullAsync(1, cancellationToken) && Enum.Parse<VehicleType>(reader.GetString(1)) is var type && counts.ContainsKey(type))
            {
                counts[type] = reader.GetInt64(2);
            }
        }

        var parks = byPark.Keys.Order()
            .Select(id => new ParkAvailability(id, byPark[id], byPark[id].Values.Sum()))
            .ToList();
        var total = types.ToDictionary(type => type, type => parks.Sum(park => park.Free[type]));
        return new AvailabilitySnapshot(query.Scope, query.Id, total, total.Values.Sum(), parks);
    }
}
