using Npgsql;
using Parking.Application.Ingestion;

namespace Parking.Infrastructure.Postgres.Ingestion;

/// <summary>
/// Loads the enrichment map (Q11) with explicit SQL over the data source, outside any request's
/// DbContext, because the map is a singleton. The slot's zone is its park's zone; the active
/// sensor is the one the partial unique index allows per slot. A lookup that the database cannot
/// answer reports <see cref="PlacementLookup.Unavailable"/>, so the event gets 503 (F3-D3).
/// </summary>
internal sealed class PostgresTopologySource(NpgsqlDataSource dataSource) : ITopologySource
{
    private const string SelectSql =
        """
        SELECT s.id, s.park_id, p.zone_id, se.id
        FROM core.slots s
        JOIN core.parks p ON p.id = s.park_id
        LEFT JOIN core.sensors se ON se.slot_id = s.id AND se.status = 'Active'
        """;

    public async Task<IReadOnlyList<SlotPlacement>> LoadAllAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(SelectSql);
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<PlacementLookup> FindAsync(Guid slotId, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand(SelectSql + " WHERE s.id = $1");
            command.Parameters.Add(new NpgsqlParameter { Value = slotId });
            var placements = await ReadAsync(command, cancellationToken);
            return PlacementLookup.Found(placements.Count == 0 ? null : placements[0]);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            return PlacementLookup.Unavailable;
        }
    }

    private static async Task<List<SlotPlacement>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var placements = new List<SlotPlacement>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            placements.Add(new SlotPlacement(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.IsDBNull(3) ? null : reader.GetGuid(3)));
        }

        return placements;
    }
}
