using Parking.Domain.Common;

namespace Parking.Application.Analytics;

/// <summary>A configured slot as the aggregation sees it: its current park, that park's zone, its type and whether it is active.</summary>
public sealed record AnalyticsSlot(Guid SlotId, Guid ParkId, Guid ZoneId, VehicleType VehicleType, bool IsActive);
