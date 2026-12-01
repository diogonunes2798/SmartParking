using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Parking.Workers.Health;

/// <summary>
/// Touches a file each time the readiness checks report healthy (F3 step 12c). A Workers container
/// has no port to probe; its compose healthcheck is "the file was written in the last minute". When
/// a check fails (PostgreSQL, MongoDB or Redis down) the file stops being updated and the container
/// turns unhealthy, as the API's <c>/health/ready</c> turns 503.
/// </summary>
internal sealed class HeartbeatHealthPublisher(string path) : IHealthCheckPublisher
{
    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (report.Status == HealthStatus.Healthy)
        {
            File.WriteAllText(path, DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }

        return Task.CompletedTask;
    }
}
