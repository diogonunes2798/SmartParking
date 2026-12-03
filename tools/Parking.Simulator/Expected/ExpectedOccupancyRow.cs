namespace Parking.Simulator.Expected;

/// <summary>One period and group of occupancy, as the report gives it.</summary>
internal sealed record ExpectedOccupancyRow(
    DateTimeOffset PeriodStart, string Key, decimal OccupiedSeconds, decimal AvailableSeconds, decimal? Rate, long Transitions);
