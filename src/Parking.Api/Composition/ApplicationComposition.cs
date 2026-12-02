using System.Text.Json.Serialization;
using FluentValidation;
using Parking.Api.Features.Reports;
using Parking.Api.Ingestion;
using Parking.Application.Common;
using Parking.Application.Ingestion;
using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;

namespace Parking.Api.Composition;

internal static class ApplicationComposition
{
    /// <summary>
    /// Use cases (scoped, like the unit of work they share), the ingestion settings (read by the
    /// event validator in every variant), validators and JSON settings. The ingestion use case
    /// needs a variant's event store, so <see cref="AddIngestion"/> is called by the variant's
    /// composition.
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        var ingestion = configuration.GetSection(IngestionSettings.SectionName).Get<IngestionSettings>() ?? new IngestionSettings();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ingestion.MaxBodyBytes, "Ingestion:MaxBodyBytes");
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ingestion.StoredBodyBytes, "Ingestion:StoredBodyBytes");
        ArgumentOutOfRangeException.ThrowIfLessThan(ingestion.MaxClockSkew, TimeSpan.Zero, "Ingestion:MaxClockSkew");
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ingestion.TopologyRefreshInterval, TimeSpan.Zero, "Ingestion:TopologyRefreshInterval");
        services.AddSingleton(ingestion);

        var reports = configuration.GetSection(ReportSettings.SectionName).Get<ReportSettings>() ?? new ReportSettings();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reports.MaxRows, "Reports:MaxRows");
        ArgumentOutOfRangeException.ThrowIfEqual(reports.MaxRows, int.MaxValue, "Reports:MaxRows");
        services.AddSingleton(reports);

        services.AddScoped<AuditedCommit>();
        services.AddScoped<CreatePark>();
        services.AddScoped<UpdatePark>();
        services.AddScoped<CreateSlot>();
        services.AddScoped<UpdateSlot>();
        services.AddScoped<CreateSensor>();
        services.AddScoped<UpdateSensor>();
        services.AddScoped<CreateTariff>();
        services.AddScoped<EndTariff>();
        services.AddScoped<OpenSession>();
        services.AddScoped<ExtendSession>();
        services.AddScoped<CloseSession>();
        services.AddScoped<PaySession>();
        services.AddScoped<RegisterDriver>();
        services.AddScoped<AddVehicle>();
        services.AddScoped<ErasePersonalData>();

        // Validators are stateless; singletons let the endpoint filter factory resolve them once.
        services.AddValidatorsFromAssemblyContaining<Program>(ServiceLifetime.Singleton, includeInternalTypes: true);
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        return services;
    }

    /// <summary>
    /// Sensor event ingestion (spec section 7.1): the use case, the enrichment map shared by every
    /// request (Q11) and its periodic reload.
    /// </summary>
    public static IServiceCollection AddIngestion(this IServiceCollection services)
    {
        services.AddSingleton<IngestionTopology>();
        services.AddScoped<IngestOccupancyEvent>();
        services.AddHostedService<TopologyRefreshWorker>();
        return services;
    }
}
