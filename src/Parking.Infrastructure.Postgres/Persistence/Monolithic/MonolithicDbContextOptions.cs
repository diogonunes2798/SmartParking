using Microsoft.EntityFrameworkCore;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic;

internal static class MonolithicDbContextOptions
{
    public static DbContextOptionsBuilder<MonolithicDbContext> Build(DbContextOptionsBuilder<MonolithicDbContext> builder, string connectionString) =>
        builder.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(ParkingDbContextOptions.MigrationsHistoryTable, MonolithicSchema.Name));
}
