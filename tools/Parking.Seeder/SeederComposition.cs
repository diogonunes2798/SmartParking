using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Parking.Application.Common;
using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Time;
using Parking.Application.Users;
using Parking.Infrastructure.Mongo;
using Parking.Infrastructure.Postgres;
using Parking.PersonalData;

namespace Parking.Seeder;

/// <summary>
/// The tool's only variant switch (architecture.md): the same configuration keys as the API, and the
/// same simulated clock. V-PG and V-MG are wired in F6.
/// </summary>
internal static class SeederComposition
{
    private const string ReadinessTag = "ready";
    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    public static ServiceProvider Build(IConfiguration configuration)
    {
        if (configuration["Persistence:Variant"] != "H")
        {
            throw new InvalidOperationException("Persistence:Variant must be H; the other variants are seeded from F6.");
        }

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning).AddSimpleConsole());
        // Before the infrastructure, whose TryAdd keeps the clock registered first.
        services.AddSingleton(ClockSetting.Create(configuration[ClockSetting.Key]));
        services.AddPostgresInfrastructure(Required(configuration, "Postgres"), ReadinessTag, CheckTimeout);
        services.AddSingleton(configuration.GetSection(MongoSettings.SectionName).Get<MongoSettings>() ?? new MongoSettings());
        services.AddMongoInfrastructure(Required(configuration, "Mongo"), ReadinessTag, CheckTimeout, configuration["Mongo:TlsCaFile"]);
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
        services.AddScoped<CatalogueSeeder>();
        services.AddScoped<HistoryLoader>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static string Required(IConfiguration configuration, string name)
    {
        var value = configuration.GetConnectionString(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"ConnectionStrings:{name} is required.")
            : value;
    }
}
