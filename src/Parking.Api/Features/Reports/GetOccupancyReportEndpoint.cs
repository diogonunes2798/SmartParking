using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Endpoints;
using Parking.Api.Security;
using Parking.Application.Analytics;

namespace Parking.Api.Features.Reports;

/// <summary>RF-05, spec section 8: read from the summaries only. Wired in V-PG and V-MG in F6, hence [FromServices].</summary>
internal sealed class GetOccupancyReportEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/reports/occupancy", HandleAsync)
            .RequireAuthorization(Roles.MunicipalManager)
            .WithName("GetOccupancyReport")
            .WithSummary("Occupancy by hour, day, week or month over [from, to) in UTC, grouped by slot, park, zone or vehicle type (RF-05); JSON or CSV.");

    private static async Task<Results<Ok<OccupancyReportResponse>, FileContentHttpResult, ProblemHttpResult>> HandleAsync(
        [AsParameters] ReportRequest request,
        [FromServices] IAnalyticsReports reports,
        [FromServices] ReportSettings settings,
        CancellationToken cancellationToken)
    {
        var query = request.ToQuery();
        // Read before the rows, so it never claims more than they include.
        var computedUntil = await reports.OccupancyComputedUntilAsync(cancellationToken);
        var rows = await reports.OccupancyAsync(query, settings.MaxRows + 1, cancellationToken);
        if (rows.Count > settings.MaxRows)
        {
            return ReportProblems.TooLarge(settings.MaxRows);
        }

        return request.IsCsv()
            ? ReportCsv.File(
                "occupancy.csv",
                "periodStart,key,occupiedSeconds,availableSeconds,rate,transitions",
                rows,
                row => $"{ReportCsv.Instant(row.PeriodStart)},{row.Key},{row.OccupiedSeconds},{row.AvailableSeconds},{row.Rate},{row.Transitions}")
            : TypedResults.Ok(new OccupancyReportResponse(
                query.From, query.To, ReportParameters.Name(query.Granularity), ReportParameters.Name(query.GroupBy), computedUntil, rows));
    }
}
