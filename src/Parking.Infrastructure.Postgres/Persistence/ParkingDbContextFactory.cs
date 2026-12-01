using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>
/// Design-time factory for <c>dotnet ef</c>. Adding a migration does not connect, so the
/// connection string only names the provider; the API host is not started.
/// </summary>
internal sealed class ParkingDbContextFactory : IDesignTimeDbContextFactory<ParkingDbContext>
{
    public ParkingDbContext CreateDbContext(string[] args) =>
        new(ParkingDbContextOptions.Build(new DbContextOptionsBuilder<ParkingDbContext>(), "Host=design-time;Database=parking").Options);
}
