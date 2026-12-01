using Microsoft.EntityFrameworkCore;
using Parking.Infrastructure.Postgres.Persistence;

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
}
