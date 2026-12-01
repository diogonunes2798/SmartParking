using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Parking.Application.Persistence;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>
/// One <c>SaveChangesAsync</c>, hence one transaction, for everything the scope registered
/// (data-access.md). A lost <c>xmin</c> race and the named uniqueness constraints become
/// <see cref="CommitResult"/> values; any other failure is unexpected and propagates.
/// </summary>
internal sealed class PostgresUnitOfWork(ParkingDbContext db) : IUnitOfWork
{
    private static readonly FrozenDictionary<string, string> KeysByConstraint = new Dictionary<string, string>
    {
        [ConstraintNames.SlotParkCode] = ConstraintKeys.SlotCodePerPark,
        [ConstraintNames.SensorActiveSlot] = ConstraintKeys.ActiveSensorPerSlot,
        [ConstraintNames.TariffZonePeriod] = ConstraintKeys.TariffPeriodPerZone,
        [ConstraintNames.SessionOpenSlot] = ConstraintKeys.OpenSessionPerSlot,
        [ConstraintNames.SessionOpenVehicle] = ConstraintKeys.OpenSessionPerVehicle,
        [ConstraintNames.PaymentSession] = ConstraintKeys.PaymentPerSession,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public async Task<CommitResult> CommitAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return CommitResult.Committed;
        }
        catch (DbUpdateConcurrencyException)
        {
            // The transaction rolled back; the tracked entities no longer match the database.
            db.ChangeTracker.Clear();
            return CommitResult.StaleVersion;
        }
        catch (DbUpdateException exception) when (TryGetConstraintKey(exception, out var key))
        {
            db.ChangeTracker.Clear();
            return CommitResult.UniqueViolation(key);
        }
    }

    private static bool TryGetConstraintKey(DbUpdateException exception, out string key)
    {
        key = string.Empty;
        return exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation,
            ConstraintName: { } constraint,
        } && KeysByConstraint.TryGetValue(constraint, out key!);
    }
}
