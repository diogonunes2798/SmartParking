using Microsoft.EntityFrameworkCore;
using Parking.Infrastructure.Postgres.Persistence;
using Parking.Infrastructure.Postgres.Persistence.Monolithic;

namespace Parking.Infrastructure.Postgres;

/// <summary>
/// Applies the migrations. It must run as the role that owns the schema, never as the
/// application role (decision F2-MIG; spec section 6.1, append-only audit).
/// </summary>
public static class ParkingDatabase
{
    public static async Task MigrateAsync(string ownerConnectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerConnectionString);

        var options = ParkingDbContextOptions.Build(new DbContextOptionsBuilder<ParkingDbContext>(), ownerConnectionString).Options;
        await using var context = new ParkingDbContext(options);
        await context.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// V-PG only, after <see cref="MigrateAsync"/>: the tables that variant H keeps in MongoDB and Redis
    /// (F6, decision 46a), with their own migrations and history.
    /// </summary>
    public static async Task MigrateMonolithicAsync(string ownerConnectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerConnectionString);

        var options = MonolithicDbContextOptions.Build(new DbContextOptionsBuilder<MonolithicDbContext>(), ownerConnectionString).Options;
        await using var context = new MonolithicDbContext(options);
        await context.Database.MigrateAsync(cancellationToken);
    }
}
