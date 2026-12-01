using Parking.Application.Messaging;
using Parking.Infrastructure.Postgres.Persistence.Records;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>
/// Variant H: the event becomes a messaging.outbox row in the scope's DbContext, so it
/// commits with the change and the audit entry (spec section 7.2). The publisher sends it later.
/// </summary>
internal sealed class PostgresOutbox(ParkingDbContext db) : IOutbox
{
    public void Enqueue(OutboxEvent outboxEvent)
    {
        ArgumentNullException.ThrowIfNull(outboxEvent);

        db.Outbox.Add(new OutboxMessage
        {
            Id = outboxEvent.EventId,
            Type = outboxEvent.Type,
            Payload = MessageJson.Serialize(outboxEvent),
            OccurredAt = outboxEvent.OccurredAt,
        });
    }
}
