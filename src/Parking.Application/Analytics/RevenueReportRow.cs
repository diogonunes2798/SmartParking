namespace Parking.Application.Analytics;

/// <summary>One period and group of revenue, counted at the payment's instant (F4-D3).</summary>
public sealed record RevenueReportRow(DateTimeOffset PeriodStart, string Key, decimal Amount, long Payments);
