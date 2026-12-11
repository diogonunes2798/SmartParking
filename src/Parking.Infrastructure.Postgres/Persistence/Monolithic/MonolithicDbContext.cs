using Microsoft.EntityFrameworkCore;
using Parking.Infrastructure.Postgres.Persistence.Monolithic.Configurations;
using Parking.Infrastructure.Postgres.Persistence.Monolithic.Records;

namespace Parking.Infrastructure.Postgres.Persistence.Monolithic;

/// <summary>
/// The tables of V-PG alone (F6, decision 46a): a context of its own, with its own migrations and
/// history, so the schema of variant H and its dataset copies stay as they are. It only describes
/// and migrates them; the stores use explicit SQL.
/// </summary>
internal sealed class MonolithicDbContext(DbContextOptions<MonolithicDbContext> options) : DbContext(options)
{
    public DbSet<OccupancyEventRow> OccupancyEvents => Set<OccupancyEventRow>();

    public DbSet<SlotStateRow> SlotStates => Set<SlotStateRow>();

    public DbSet<RejectedEventRow> RejectedEvents => Set<RejectedEventRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new OccupancyEventRowConfiguration());
        modelBuilder.ApplyConfiguration(new SlotStateRowConfiguration());
        modelBuilder.ApplyConfiguration(new RejectedEventRowConfiguration());
        SnakeCaseNames.Apply(modelBuilder.Model);
    }
}
