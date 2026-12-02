using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Endpoints;
using Parking.Api.Security;
using Parking.Application.Analytics;

namespace Parking.Api.Features.Reports;

/// <summary>RF-05, spec section 8: revenue at the payment's instant (F4-D3), from the summaries only.</summary>
internal sealed class GetRevenueReportEndpoint : IEndpoint
{
    public void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/reports/revenue", HandleAsync)
            .RequireAuthorization(Roles.MunicipalManager)
            .WithName("GetRevenueReport")
            .WithSummary("Revenue by hour, day, week or month over [from, to) in UTC, grouped by slot, park, zone or vehicle type (RF-05); JSON or CSV.");

    private static async Task<Results<Ok<RevenueReportResponse>, FileContentHttpResult, ProblemHttpResult>> HandleAsync(
        [AsParameters] ReportRequest request,
        [FromServices] IAnalyticsReports reports,
        [FromServices] ReportSettings settings,
        CancellationToken cancellationToken)
    {
        var query = request.ToQuery();
        var rows = await reports.RevenueAsync(query, settings.MaxRows + 1, cancellationToken);
        if (rows.Count > settings.MaxRows)
        {
            return ReportProblems.TooLarge(settings.MaxRows);
        }

        return request.IsCsv()
            ? ReportCsv.File(
                "revenue.csv",
                "periodStart,key,amount,payments",
                rows,
                row => $"{ReportCsv.Instant(row.PeriodStart)},{row.Key},{row.Amount},{row.Payments}")
            : TypedResults.Ok(new RevenueReportResponse(
                query.From, query.To, ReportParameters.Name(query.Granularity), ReportParameters.Name(query.GroupBy), rows));
    }
}
