namespace Parking.Application.Analytics;

/// <summary>The periods starting in [<see cref="From"/>, <see cref="To"/>), grouped by one dimension.</summary>
public sealed record ReportQuery(DateTimeOffset From, DateTimeOffset To, ReportGranularity Granularity, ReportGroupBy GroupBy);
