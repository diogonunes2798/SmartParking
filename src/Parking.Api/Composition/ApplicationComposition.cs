using System.Text.Json.Serialization;
using FluentValidation;
using Parking.Application.Common;
using Parking.Application.Parks;

namespace Parking.Api.Composition;

internal static class ApplicationComposition
{
    /// <summary>Use cases (scoped, like the unit of work they share), validators and JSON settings.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ConfigurationChange>();
        services.AddScoped<CreatePark>();
        services.AddScoped<UpdatePark>();

        // Validators are stateless; singletons let the endpoint filter factory resolve them once.
        services.AddValidatorsFromAssemblyContaining<Program>(ServiceLifetime.Singleton, includeInternalTypes: true);
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        return services;
    }
}
