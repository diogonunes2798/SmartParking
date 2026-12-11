using Parking.Application.Analytics;
using Parking.Application.Messaging;
using Parking.Application.Sessions;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic;

/// <summary>
/// V-PG (Q1): no outbox is written. The scope keeps what its commit has to apply, the revenue of the
/// payments, and <see cref="MonolithicUnitOfWork"/> applies it in the same transaction.
/// </summary>
internal sealed class MonolithicOutbox : IOutbox
{
    private readonly List<RevenueEntry> revenue = [];

    public void Enqueue(OutboxEvent outboxEvent)
    {
        ArgumentNullException.ThrowIfNull(outboxEvent);

        if (!MonolithicEvents.Handles(outboxEvent.GetType()))
        {
            throw new InvalidOperationException($"V-PG does not say what to do with {outboxEvent.Type}.");
        }

        if (outboxEvent is SessionPaid paid)
        {
            revenue.Add(RevenueEntry.From(paid));
        }
    }

    /// <summary>What was enqueued since the last call; a commit takes it whether or not it succeeds.</summary>
    public IReadOnlyList<RevenueEntry> TakeRevenue()
    {
        RevenueEntry[] taken = [.. revenue];
        revenue.Clear();
        return taken;
    }
}
