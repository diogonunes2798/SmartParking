using Parking.Application.Analytics;

namespace Parking.Api.Features.Reports;

/// <summary><c>computedUntil</c>: the periods after it, or reaching past it, are not complete yet.</summary>
internal sealed record OccupancyReportResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    string Granularity,
    string GroupBy,
    DateTimeOffset? ComputedUntil,
    IReadOnlyList<OccupancyReportRow> Rows);
