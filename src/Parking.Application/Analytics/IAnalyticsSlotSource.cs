namespace Parking.Application.Analytics;

/// <summary>Every configured slot, for the aggregation.</summary>
public interface IAnalyticsSlotSource
{
    Task<IReadOnlyList<AnalyticsSlot>> ListAsync(CancellationToken cancellationToken);
}
