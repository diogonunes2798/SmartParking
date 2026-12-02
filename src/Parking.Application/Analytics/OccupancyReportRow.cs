namespace Parking.Application.Analytics;

/// <summary>
/// One period and group. <see cref="Key"/> is an id or a vehicle type name; <see cref="Rate"/> is
/// the summed occupied seconds over the summed available seconds (F4-REPORT).
/// </summary>
public sealed record OccupancyReportRow(
    DateTimeOffset PeriodStart, string Key, decimal OccupiedSeconds, decimal AvailableSeconds, decimal? Rate, long Transitions);
