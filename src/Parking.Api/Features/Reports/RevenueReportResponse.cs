using Parking.Application.Analytics;

namespace Parking.Api.Features.Reports;

internal sealed record RevenueReportResponse(
    DateTimeOffset From, DateTimeOffset To, string Granularity, string GroupBy, IReadOnlyList<RevenueReportRow> Rows);
