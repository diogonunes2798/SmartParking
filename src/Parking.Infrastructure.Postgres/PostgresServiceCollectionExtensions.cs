using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Auditing;
using Parking.Application.Ingestion;
using Parking.Application.Messaging;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Infrastructure.Postgres.Ingestion;
using Parking.Infrastructure.Postgres.Messaging;
using Parking.Infrastructure.Postgres.Persistence;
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

        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres", failureStatus: null, tags: [readinessTag], timeout: checkTimeout);

        return services;
    }
}
