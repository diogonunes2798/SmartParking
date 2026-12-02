namespace Parking.Application.Analytics;

/// <summary>
/// Where the aggregation stands. Hours in [<see cref="From"/>, <see cref="Until"/>) have been
/// computed; events received before <see cref="ReceivedWatermark"/> are in them. Hours before
/// <see cref="ArchivedBefore"/> are frozen because their events were archived (F4-D1).
/// </summary>
public sealed record AggregationState(
    DateTimeOffset From, DateTimeOffset Until, DateTimeOffset ReceivedWatermark, DateTimeOffset? ArchivedBefore);
