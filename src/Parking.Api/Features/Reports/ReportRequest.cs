namespace Parking.Api.Features.Reports;

/// <summary>
/// Query of GET /reports/occupancy and /reports/revenue (spec section 8; F4-REPORT). Everything is
/// bound as text, so a missing or unreadable value answers <c>validation-failed</c> by field.
/// </summary>
internal sealed record ReportRequest(string? From, string? To, string? Granularity, string? GroupBy, string? Format);
