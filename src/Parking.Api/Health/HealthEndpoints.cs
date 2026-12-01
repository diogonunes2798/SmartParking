using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Parking.Api.Composition;

namespace Parking.Api.Health;

/// <summary>
/// Operational probes at the root, outside the API version (decision F1-HEALTH).
/// Liveness runs no checks; readiness checks the engines of the configured variant.
/// </summary>
internal static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
            .AllowAnonymous()
            .ExcludeFromDescription();

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(PersistenceComposition.ReadinessTag),
        })
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }
}
