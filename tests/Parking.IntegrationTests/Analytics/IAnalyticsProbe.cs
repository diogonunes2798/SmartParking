namespace Parking.IntegrationTests.Analytics;

/// <summary>The summaries and the state of the aggregation and the lifecycle, wherever the variant keeps them.</summary>
public interface IAnalyticsProbe
{
    Task<List<(DateTimeOffset Period, decimal Occupied, decimal Available, int Transitions)>> RowsAsync(string level, Guid slotId);

    /// <summary>The stored rates, to six places.</summary>
    Task<List<decimal>> RatesAsync(string level, Guid slotId);

    /// <summary>Every occupancy summary, as text that is equal when nothing changed.</summary>
    Task<List<string>> DumpAsync();

    Task<(Guid ParkId, Guid ZoneId, string VehicleType)> DimensionsAsync(string level, Guid slotId);

    /// <summary>Moves a slot behind the API's back, as a change after the aggregation would.</summary>
    Task MoveSlotAsync(Guid slotId, Guid parkId, string vehicleType);

    Task SetAggregatedUntilAsync(DateTimeOffset instant);

    Task SetArchivedBeforeAsync(DateTimeOffset instant);

    Task<DateTimeOffset?> ArchivedBeforeAsync();

    Task<List<(Guid Id, string State, string File, int Count, string Sha256)>> BatchesAsync();
}
