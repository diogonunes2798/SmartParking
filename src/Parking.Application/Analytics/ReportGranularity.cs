namespace Parking.Application.Analytics;

/// <summary>The levels the summaries are kept at (spec section 6.1); weeks are ISO 8601, in UTC (Q13).</summary>
public enum ReportGranularity
{
    Hour,
    Day,
    Week,
    Month,
}
