using Parking.Application.Sessions;
using Parking.Domain.Common;

namespace Parking.Application.Analytics;

/// <summary>
/// What one payment adds to the revenue aggregates: it counts at <see cref="PaidAt"/> (F4-D3), for
/// the slot, park, zone and vehicle type fixed when the session opened (F4-D4, F4-D11). The mapping
/// lives here so the variants without a bus (Q1) can apply the same entry in the command's transaction.
/// </summary>
public sealed record RevenueEntry(Guid SlotId, Guid ParkId, Guid ZoneId, VehicleType VehicleType, DateTimeOffset PaidAt, decimal Amount)
{
    public static RevenueEntry From(SessionPaid paid)
    {
        ArgumentNullException.ThrowIfNull(paid);
        return new RevenueEntry(paid.SlotId, paid.ParkId, paid.ZoneId, paid.VehicleType, paid.PaidAt, paid.Amount);
    }
}
