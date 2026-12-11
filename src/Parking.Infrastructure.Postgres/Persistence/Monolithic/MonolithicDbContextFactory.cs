using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic;

/// <summary>Design-time factory for <c>dotnet ef --context MonolithicDbContext</c>; adding a migration does not connect.</summary>
internal sealed class MonolithicDbContextFactory : IDesignTimeDbContextFactory<MonolithicDbContext>
{
    public MonolithicDbContext CreateDbContext(string[] args) =>
        new(MonolithicDbContextOptions.Build(new DbContextOptionsBuilder<MonolithicDbContext>(), "Host=design-time;Database=parking").Options);
}
