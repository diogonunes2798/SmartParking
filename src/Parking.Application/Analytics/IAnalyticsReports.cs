namespace Parking.Application.Analytics;

/// <summary>
/// The reports of RF-05, read from the summaries only (data-access.md), ordered by period and key.
/// At most <c>limit</c> rows are returned, so a caller asks for one more than it accepts.
/// </summary>
public interface IAnalyticsReports
{
    Task<IReadOnlyList<OccupancyReportRow>> OccupancyAsync(ReportQuery query, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<RevenueReportRow>> RevenueAsync(ReportQuery query, int limit, CancellationToken cancellationToken);

    /// <summary>The end of the last hour the occupancy summaries include; null before the first aggregation.</summary>
    Task<DateTimeOffset?> OccupancyComputedUntilAsync(CancellationToken cancellationToken);
}
