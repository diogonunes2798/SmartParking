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

/// <summary>The tool's only variant switch (architecture.md), mirroring the API's own composition (F6, step 8).</summary>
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
        switch (variant)
        {
            case "H":
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                services.AddSingleton(MongoSettingsOf(configuration));
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
                services.AddMongoEventImport();
                services.AddSingleton<ISeedStore, MongoSeedStore>();
                break;
            case "VPG":
                // Events and slot states in PostgreSQL, commands without an outbox (Q1); no MongoDB.
                services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
                services.AddPostgresMonolithicIngestion();
                services.AddPostgresMonolithicCommands();
                services.AddSingleton<ISeedStore, NoSeedStore>();
                break;
            case "VMG":
                // The same in MongoDB alone; no PostgreSQL.
                services.AddSingleton(MongoSettingsOf(configuration));
                services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
                services.AddMongoMonolithicIngestion();
                services.AddMongoMonolithicCommands();
                services.AddMongoMonolithicAnalytics();
                services.AddSingleton<ISeedStore, MongoSeedStore>();
                break;
            default:
                throw new InvalidOperationException($"Persistence:Variant must be H, VPG or VMG; got '{variant}'.");
        }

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

    private static MongoSettings MongoSettingsOf(IConfiguration configuration) =>
        configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings();

    private static string Required(IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"ConnectionStrings:{name} is required.")
            : value;
    }
}
