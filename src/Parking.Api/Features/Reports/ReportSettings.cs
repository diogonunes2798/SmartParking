namespace Parking.Api.Features.Reports;

/// <summary>Configuration section <c>Reports</c>: the most rows a report returns (F4-REPORT).</summary>
internal sealed record ReportSettings
{
    public const string SectionName = "Reports";

    public int MaxRows { get; init; } = 200_000;
}
