using System.Diagnostics;

namespace Parking.Api.Errors;

internal static class ProblemDetailsComposition
{
    /// <summary>
    /// Every error response is ProblemDetails with a stable <c>code</c> and the trace ID,
    /// including the empty 401/403/404 the framework produces (via UseStatusCodePages).
    /// </summary>
    public static IServiceCollection AddParkingProblemDetails(this IServiceCollection services)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var problem = context.ProblemDetails;
            problem.Extensions.TryAdd("code", ErrorCodes.ForStatus(problem.Status ?? StatusCodes.Status500InternalServerError));
            problem.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        });
        services.AddExceptionHandler<UnexpectedErrorHandler>();

        return services;
    }
}
