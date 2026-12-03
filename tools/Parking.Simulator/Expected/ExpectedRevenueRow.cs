namespace Parking.Simulator.Expected;

/// <summary>One period and group of revenue, as the report gives it.</summary>
internal sealed record ExpectedRevenueRow(DateTimeOffset PeriodStart, string Key, decimal Amount, long Payments);
