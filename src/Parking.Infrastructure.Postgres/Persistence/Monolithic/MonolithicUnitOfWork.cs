using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Parking.Application.Persistence;
using Parking.Infrastructure.Postgres.Analytics;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic;

/// <summary>
/// V-PG (Q1): the changes and the audit entry of the scope, then the revenue of its payments, in one
/// transaction. The save is that of <see cref="PostgresUnitOfWork"/>, so a lost version and a broken
/// uniqueness rule give the same results as in variant H.
/// </summary>
internal sealed class MonolithicUnitOfWork(ParkingDbContext db, PostgresUnitOfWork save, MonolithicOutbox outbox) : IUnitOfWork
{
    public async Task<CommitResult> CommitAsync(CancellationToken cancellationToken)
    {
        var revenue = outbox.TakeRevenue();
        if (revenue.Count == 0)
        {
            return await save.CommitAsync(cancellationToken);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var result = await save.CommitAsync(cancellationToken);
        if (result != CommitResult.Committed)
        {
            return result;
        }

        await PostgresRevenueLedger.AddAsync(
            (NpgsqlConnection)db.Database.GetDbConnection(), (NpgsqlTransaction)transaction.GetDbTransaction(), revenue, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return CommitResult.Committed;
    }
}
