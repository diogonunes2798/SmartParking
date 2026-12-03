using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Parking.Application.Diagnostics;

namespace Parking.Telemetry;

/// <summary>
/// The OpenTelemetry registration shared by the API and the Workers host (spec section 11: one
/// trace per event). It registers the application's sources by name, Npgsql's and the runtime
/// metrics; the API adds ASP.NET Core's instrumentation through the callbacks. Export is OTLP and
/// only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (compose sets it to the Prometheus and
/// collector endpoints of the observability stack), so a host without a backend exports nothing.
/// </summary>
public static class TelemetryComposition
{
    public static IServiceCollection AddParkingTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceName,
        Action<TracerProviderBuilder>? configureTracing = null,
        Action<MeterProviderBuilder>? configureMetrics = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        // IMeterFactory: the meters of a host are scoped to it (the consistency window).
        services.AddMetrics();
        services.AddHostedService<ClockReport>();

        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceInstanceId: Environment.MachineName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(TelemetryNames.IngestionSource, TelemetryNames.ProjectionSource, TelemetryNames.RedisSource)
                    .AddNpgsql();
                configureTracing?.Invoke(tracing);
            })
            .WithMetrics(metrics =>
            {
                metrics.AddRuntimeInstrumentation().AddMeter(TelemetryNames.Meter);
                configureMetrics?.Invoke(metrics);
            });

        if (!string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        return services;
    }
}
