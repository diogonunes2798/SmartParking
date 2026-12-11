using Microsoft.EntityFrameworkCore;
using Parking.Domain.Parks;
using Parking.Domain.Sensors;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;
using Parking.Infrastructure.Postgres.Persistence.Records;

namespace Parking.Infrastructure.Postgres.Persistence;

/// <summary>
/// The relational model of variant H (spec section 6.1). It stays inside this project:
/// Application sees only the repository, audit, outbox and unit-of-work interfaces.
/// </summary>
internal sealed class ParkingDbContext(DbContextOptions<ParkingDbContext> options) : DbContext(options)
{
    public DbSet<Park> Parks => Set<Park>();

    public DbSet<ParkingSlot> Slots => Set<ParkingSlot>();

    public DbSet<Sensor> Sensors => Set<Sensor>();

    public DbSet<Tariff> Tariffs => Set<Tariff>();

    public DbSet<User> Users => Set<User>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();

    public DbSet<ParkingSession> Sessions => Set<ParkingSession>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    public DbSet<InboxEntry> Inbox => Set<InboxEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("postgis");
        modelBuilder.HasPostgresExtension("btree_gist");
        // The tables of V-PG belong to its own context (MonolithicDbContext), not to this schema.
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(ParkingDbContext).Assembly, type => type.Namespace?.Contains(".Monolithic.", StringComparison.Ordinal) != true);
        SnakeCaseNames.Apply(modelBuilder.Model);
    }
}
