using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Common;
using Parking.Application.Ingestion;
using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Time;
using Parking.Application.Users;
using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.PersonalData;
using Parking.Infrastructure.Postgres;

namespace Parking.Seeder;

/// <summary>The tool's only variant switch (architecture.md); V-PG and V-MG come in F6.</summary>
internal static class SeederComposition
{
    private const string ReadinessTag = "ready";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    public static IServiceCollection AddSeeder(this IServiceCollection services, IConfiguration configuration)
    {
        // First: the PostgreSQL infrastructure keeps a clock already registered.
        services.AddSingleton<TimeProvider>(OffsetTimeProvider.FromSetting(configuration[OffsetTimeProvider.SettingName]));
        services.AddLogging();

        var variant = configuration["Persistence:Variant"];
        if (variant != "H")
        {
            throw new InvalidOperationException($"Persistence:Variant must be H for now; got '{variant}'.");
        }

        services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
        services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
        services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
        services.AddMongoEventImport();
        services.AddPersonalDataProtection(configuration);

        services.AddScoped<AuditedCommit>();
        services.AddScoped<CreatePark>();
        services.AddScoped<CreateSlot>();
        services.AddScoped<CreateSensor>();
        services.AddScoped<CreateTariff>();
        services.AddScoped<RegisterDriver>();
        services.AddScoped<AddVehicle>();
        services.AddScoped<AddPaymentMethod>();
        services.AddScoped<OpenSession>();
        services.AddScoped<ImportOccupancyHistory>();
        services.AddSingleton<CatalogueSeeder>();
        services.AddSingleton<HistoryLoader>();
        return services;
    }

    private static string Required(IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"ConnectionStrings:{name} is required.")
            : value;
    }
}
