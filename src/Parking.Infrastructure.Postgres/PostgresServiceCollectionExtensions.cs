using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Parking.Application.Analytics;
using Parking.Application.Auditing;
using Parking.Application.Availability;
using Parking.Application.Ingestion;
using Parking.Application.Lifecycle;
using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Rebuild;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Infrastructure.Postgres.Analytics;
using Parking.Infrastructure.Postgres.Availability;
using Parking.Infrastructure.Postgres.Ingestion;
using Parking.Infrastructure.Postgres.Lifecycle;
using Parking.Infrastructure.Postgres.Messaging;
using Parking.Infrastructure.Postgres.Persistence;
using Parking.Infrastructure.Postgres.Persistence.Monolithic;
using Parking.Infrastructure.Postgres.Repositories;

namespace Parking.Infrastructure.Postgres;

public static class PostgresServiceCollectionExtensions
{
    /// <summary>
    /// Registers the PostgreSQL data source, the scoped <see cref="ParkingDbContext"/> shared by
    /// the repositories and the unit of work of a request, and the readiness check.
    /// </summary>
    public static IServiceCollection AddPostgresInfrastructure(
        this IServiceCollection services, string connectionString, string readinessTag, TimeSpan checkTimeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
        // The inbox stamps processed_at; a host that registered its own clock (tests) keeps it.
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<ParkingDbContext>((provider, options) =>
            ParkingDbContextOptions.Build(options, provider.GetRequiredService<NpgsqlDataSource>()));

        services.AddScoped<IUnitOfWork, PostgresUnitOfWork>();
        services.AddScoped<IAuditLog, PostgresAuditLog>();
        services.AddScoped<IOutbox, PostgresOutbox>();
        services.AddScoped<IOutboxStore, PostgresOutboxStore>();
        services.AddScoped<IParkRepository, ParkRepository>();
        services.AddScoped<ISlotRepository, SlotRepository>();
        services.AddScoped<ISensorRepository, SensorRepository>();
        services.AddScoped<ITariffRepository, TariffRepository>();
        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddSingleton<ITopologySource, PostgresTopologySource>();
        services.AddSingleton<IInbox, PostgresInbox>();
        services.AddSingleton<IInboxRetention, PostgresInboxRetention>();
        services.AddSingleton<IRevenueLedger, PostgresRevenueLedger>();
        services.AddSingleton<IAnalyticsReports, PostgresAnalyticsReports>();
        services.AddSingleton<IArchiveCatalog, PostgresArchiveCatalog>();
        services.AddSingleton<IAvailabilityConfigurationSource, PostgresAvailabilityConfigurationSource>();
        services.AddSingleton<IAnalyticsSlotSource, PostgresAnalyticsSlotSource>();
        services.AddSingleton<IOccupancySummaryStore, PostgresOccupancySummaryStore>();
        services.AddSingleton<IOutboxReconciliationStore, PostgresOutboxReconciliationStore>();

        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }

    /// <summary>
    /// V-PG: accepted and rejected events in PostgreSQL, where variant H uses MongoDB. The state of each slot
    /// is written with its event. Needs <see cref="AddPostgresInfrastructure"/> and the tables of
    /// <see cref="ParkingDatabase.MigrateMonolithicAsync"/>.
    /// </summary>
    public static IServiceCollection AddPostgresMonolithicIngestion(this IServiceCollection services)
    {
        services.AddSingleton<IOccupancyEventStore, PostgresOccupancyEventStore>();
        services.AddSingleton<IRejectedEventStore, PostgresRejectedEventStore>();
        services.AddSingleton<IOccupancyEventImport, PostgresOccupancyEventImport>();
        services.AddSingleton<IOccupancyHistory, PostgresOccupancyHistory>();
        return services;
    }

    /// <summary>
    /// V-PG (Q1): replaces the outbox and the unit of work of <see cref="AddPostgresInfrastructure"/>, so that a
    /// command's effects are applied in its own transaction and nothing is published.
    /// </summary>
    public static IServiceCollection AddPostgresMonolithicCommands(this IServiceCollection services)
    {
        services.AddScoped<PostgresUnitOfWork>();
        services.AddScoped<MonolithicOutbox>();
        services.Replace(ServiceDescriptor.Scoped<IOutbox>(provider => provider.GetRequiredService<MonolithicOutbox>()));
        services.Replace(ServiceDescriptor.Scoped<IUnitOfWork, MonolithicUnitOfWork>());
        return services;
    }

    /// <summary>V-PG, Workers host: the lifecycle's events and its cold storage (decision 45a). Needs <see cref="LifecycleSettings"/>.</summary>
    public static IServiceCollection AddPostgresMonolithicArchive(this IServiceCollection services)
    {
        services.AddSingleton<IArchivableEvents, PostgresArchivableEvents>();
        services.AddSingleton<IEventArchive, PostgresEventArchive>();
        return services;
    }

    /// <summary>V-PG, Workers host: deletes expired rejected events, as the TTL of variant H does.</summary>
    public static IServiceCollection AddPostgresRejectedEventPurge(this IServiceCollection services)
    {
        services.AddHostedService<RejectedEventPurge>();
        return services;
    }

    /// <summary>V-PG: availability and nearby parks counted in PostgreSQL, where variant H reads Redis.</summary>
    public static IServiceCollection AddPostgresMonolithicAvailability(this IServiceCollection services)
    {
        services.AddSingleton<IAvailabilityReadModel, PostgresAvailabilityReadModel>();
        services.AddSingleton<INearbyParks, PostgresNearbyParks>();
        return services;
    }
}
