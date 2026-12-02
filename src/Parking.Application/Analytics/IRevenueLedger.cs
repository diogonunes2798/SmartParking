namespace Parking.Application.Analytics;

/// <summary>The revenue aggregates (spec section 6.1), written once per message.</summary>
public interface IRevenueLedger
{
    /// <summary>
    /// In one transaction, records the messages in the inbox of <paramref name="consumer"/> and adds
    /// the revenue of those that were not there yet to the hour, day, week and month of their payment
    /// (UTC, Q13). Revenue is additive, so the inbox and the sums must commit together (F4-AGG).
    /// </summary>
    Task ApplyAsync(string consumer, IReadOnlyCollection<RevenueMessage> messages, CancellationToken cancellationToken);
}
