using Npgsql;
using Parking.Application.Analytics;
using Parking.Domain.Common;

namespace Parking.Infrastructure.Postgres.Analytics;

/// <summary>Every configured slot with its park's zone, with explicit SQL outside any request's DbContext.</summary>
internal sealed class PostgresAnalyticsSlotSource(NpgsqlDataSource dataSource) : IAnalyticsSlotSource
{
    public async Task<IReadOnlyList<AnalyticsSlot>> ListAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT s.id, s.park_id, p.zone_id, s.vehicle_type, s.is_active FROM core.slots s JOIN core.parks p ON p.id = s.park_id");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var slots = new List<AnalyticsSlot>();
        while (await reader.ReadAsync(cancellationToken))
        {
            slots.Add(new AnalyticsSlot(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), Enum.Parse<VehicleType>(reader.GetString(3)), reader.GetBoolean(4)));
        }

        return slots;
    }
}
