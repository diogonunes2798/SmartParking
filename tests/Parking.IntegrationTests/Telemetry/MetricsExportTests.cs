using System.Globalization;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.Application.Diagnostics;
using Parking.IntegrationTests.Fixtures;
using Parking.Telemetry;

namespace Parking.IntegrationTests.Telemetry;

/// <summary>
/// F5 step 9: the metrics leave a host and reach Prometheus itself, through the real registration and
/// only the settings the compose file gives. Prometheus takes metrics alone, over HTTP, so a collector
/// setting that sends every signal over gRPC would lose them without an error.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MetricsExportTests : IAsyncLifetime
{
    private const int Port = 9090;

    private readonly IContainer prometheus = new ContainerBuilder(TestImages.Prometheus)
        .WithCommand("--config.file=/etc/prometheus/prometheus.yml", "--web.enable-otlp-receiver")
        .WithPortBinding(Port, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(Port).ForPath("/-/ready")))
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await prometheus.StartAsync(Ct);

    public ValueTask DisposeAsync() => prometheus.DisposeAsync();

    [Fact]
    public async Task AddParkingTelemetry_MetricsEndpointOfPrometheus_PrometheusReceivesTheConsistencyWindow()
    {
        var address = new UriBuilder("http", prometheus.Hostname, prometheus.GetMappedPublicPort(Port)).Uri;
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration["OTEL_EXPORTER_OTLP_METRICS_ENDPOINT"] = new Uri(address, "/api/v1/otlp/v1/metrics").ToString();
        builder.Configuration["OTEL_METRIC_EXPORT_INTERVAL"] = "1000";
        builder.Services.AddParkingTelemetry(builder.Configuration, "parking-test");
        builder.Services.AddSingleton<ConsistencyMetrics>();
        using var host = builder.Build();
        await host.StartAsync(Ct);

        host.Services.GetRequiredService<ConsistencyMetrics>().RecordOccupancy(TimeSpan.FromMilliseconds(40));

        // The default interval is 60 s: arriving well before it also proves the interval is read.
        using var client = new HttpClient { BaseAddress = address };
        var count = await WaitForCountAsync(client, TimeSpan.FromSeconds(20));
        await host.StopAsync(Ct);
        Assert.True(count >= 1, $"observations of at most 1 s: {count}");
    }

    // The observations of at most 1 s, the bound of RNF-01, once there is one or the time is up. The provider takes the
    // application's meter from the whole process, so tests running beside this one add observations of their own, some
    // longer than 1 s: the first export can hold only those.
    private static async Task<int> WaitForCountAsync(HttpClient client, TimeSpan limit)
    {
        var query = Uri.EscapeDataString("{__name__=~'parking_consistency_window.*_bucket', le=~'1|1[.]0', job='parking-test', consumer='occupancy'}");
        var until = TimeProvider.System.GetUtcNow() + limit;
        var count = 0;
        while (count < 1 && TimeProvider.System.GetUtcNow() < until)
        {
            using var answer = JsonDocument.Parse(await client.GetStringAsync(new Uri($"/api/v1/query?query={query}", UriKind.Relative), Ct));
            var series = answer.RootElement.GetProperty("data").GetProperty("result");
            if (series.GetArrayLength() > 0)
            {
                count = int.Parse(series[0].GetProperty("value")[1].GetString()!, CultureInfo.InvariantCulture);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        }

        return count;
    }
}
