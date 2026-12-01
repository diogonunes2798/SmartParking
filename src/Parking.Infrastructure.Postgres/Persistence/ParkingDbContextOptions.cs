using Microsoft.EntityFrameworkCore;

namespace Parking.Infrastructure.Postgres.Persistence;

internal static class ParkingDbContextOptions
{
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public static DbContextOptionsBuilder<ParkingDbContext> Build(DbContextOptionsBuilder<ParkingDbContext> builder, string connectionString) =>
        builder.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, "public"));
}
