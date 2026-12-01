namespace Parking.Application.Auditing;

/// <summary>The append-only audit (spec section 6.1), written in the unit of work's transaction.</summary>
public interface IAuditLog
{
    void Record(AuditRecord record);
}
