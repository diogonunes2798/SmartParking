using Parking.Api.Validation;

namespace Parking.Api.Endpoints;

internal static class EndpointComposition
{
    public const string ApiPrefix = "/api/v1";

    /// <summary>Registers every <see cref="IEndpoint"/> of this assembly, in a stable order.</summary>
    public static IServiceCollection AddEndpoints(this IServiceCollection services)
    {
        var endpointTypes = typeof(EndpointComposition).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IEndpoint).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal);

        foreach (var type in endpointTypes)
        {
            services.AddSingleton(typeof(IEndpoint), type);
        }

        return services;
    }

    /// <summary>
    /// Maps every registered endpoint under the API prefix. Resolving them from DI
    /// lets tests add probe endpoints that run through the real pipeline.
    /// </summary>
    public static IEndpointRouteBuilder MapEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup(ApiPrefix)
            .AddEndpointFilterFactory(RequestValidation.Create)
            .ProducesValidationProblem();

        foreach (var endpoint in app.ServiceProvider.GetServices<IEndpoint>())
        {
            endpoint.Map(api);
        }

        return app;
    }
}
