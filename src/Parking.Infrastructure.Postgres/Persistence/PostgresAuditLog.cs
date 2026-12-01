using Parking.Application.Auditing;
using Parking.Infrastructure.Postgres.Persistence.Records;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>Adds an audit.entries row to the scope's DbContext, committed with the change.</summary>
internal sealed class PostgresAuditLog(ParkingDbContext db) : IAuditLog
{
    public void Record(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        db.AuditEntries.Add(new AuditEntry
        {
            Id = Guid.CreateVersion7(),
            OccurredAt = record.OccurredAt,
            ActorId = record.ActorId,
            Action = record.Action,
            EntityType = record.EntityType,
            EntityId = record.EntityId,
            Data = MessageJson.Serialize(record.Details),
        });
    }
}
