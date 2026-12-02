namespace Parking.Application.Analytics;

/// <summary>
/// One aggregation run: the hour rows written, and the late events older than the archived boundary,
/// which are stored but do not change the archived hours (F4-D1).
/// </summary>
public sealed record AggregationResult(int HourRows, long LateBeforeArchive);
