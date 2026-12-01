using System.Text.Json.Serialization;
using FluentValidation;
using Parking.Application.Common;
using Parking.Application.Parks;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;

namespace Parking.Api.Composition;

internal static class ApplicationComposition
{
    /// <summary>Use cases (scoped, like the unit of work they share), validators and JSON settings.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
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

        // Validators are stateless; singletons let the endpoint filter factory resolve them once.
        services.AddValidatorsFromAssemblyContaining<Program>(ServiceLifetime.Singleton, includeInternalTypes: true);
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        return services;
    }
}
