using Microsoft.EntityFrameworkCore;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Parking.Infrastructure.Postgres.Persistence;

internal static class ParkingDbContextOptions
{
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public static DbContextOptionsBuilder<ParkingDbContext> Build(DbContextOptionsBuilder<ParkingDbContext> builder, string connectionString) =>
        builder.UseNpgsql(connectionString, Configure);

    public static DbContextOptionsBuilder Build(DbContextOptionsBuilder builder, NpgsqlDataSource dataSource) =>
        builder.UseNpgsql(dataSource, Configure);

    // No EnableRetryOnFailure: a retried commit could double-apply a command (B3).
    private static void Configure(NpgsqlDbContextOptionsBuilder npgsql) =>
        npgsql.MigrationsHistoryTable(MigrationsHistoryTable, "public");
}
