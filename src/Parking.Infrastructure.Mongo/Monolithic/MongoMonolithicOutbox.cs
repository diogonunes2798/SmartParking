using Parking.Application.Analytics;
using Parking.Application.Messaging;
using Parking.Application.Sessions;

namespace Parking.Infrastructure.Mongo.Monolithic;

/// <summary>V-MG (Q1): no outbox is written; a payment's revenue joins the command's transaction.</summary>
internal sealed class MongoMonolithicOutbox(MongoCommandContext context) : IOutbox
{
    public void Enqueue(OutboxEvent outboxEvent)
    {
        ArgumentNullException.ThrowIfNull(outboxEvent);

        if (!MonolithicEvents.Handles(outboxEvent.GetType()))
        {
            throw new InvalidOperationException($"V-MG does not say what to do with {outboxEvent.Type}.");
        }

        if (outboxEvent is SessionPaid paid)
        {
            context.Revenue.Add(RevenueEntry.From(paid));
        }
    }
}
