using Npgsql;
using Parking.Application.Rebuild;

namespace Parking.Infrastructure.Postgres;

/// <summary>
/// The parks and slots as the rebuild applies them, with explicit SQL. <c>version</c> is the entity's
/// own counter, the value its last <c>parks.changed</c> or <c>slots.changed</c> carried (F2-EVENTS).
/// </summary>
internal sealed class PostgresAvailabilityConfigurationSource(NpgsqlDataSource dataSource) : IAvailabilityConfigurationSource
{
    public async Task<IReadOnlyList<ParkSnapshot>> ListParksAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT id, version, zone_id, operator_id, name, capacity, type, latitude, longitude FROM core.parks");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var parks = new List<ParkSnapshot>();
        while (await reader.ReadAsync(cancellationToken))
        {
            parks.Add(new ParkSnapshot(
                reader.GetGuid(0), reader.GetInt64(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetString(4),
                reader.GetInt32(5), reader.GetString(6), reader.GetDouble(7), reader.GetDouble(8)));
        }

        return parks;
    }

    public async Task<IReadOnlyList<SlotSnapshot>> ListSlotsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT id, version, park_id, vehicle_type, is_active FROM core.slots");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var slots = new List<SlotSnapshot>();
        while (await reader.ReadAsync(cancellationToken))
        {
            slots.Add(new SlotSnapshot(reader.GetGuid(0), reader.GetInt64(1), reader.GetGuid(2), reader.GetString(3), reader.GetBoolean(4)));
        }

        return slots;
    }
}
