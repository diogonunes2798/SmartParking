using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Parking.Application.Projection;
using Parking.Application.Republishing;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;

namespace Parking.IntegrationTests.Telemetry;

/// <summary>
/// F3 step 12a (spec section 11: one trace per event). One test follows the parent and child chain of
/// an event with a listener that sees every source; the others go through each host's real
/// OpenTelemetry registration with an in-memory exporter, because a listener on everything would
/// pass even if a host forgot to register a source and production dropped those spans silently.
/// </summary>
[Trait("Category", "Integration")]
public sealed class TraceTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static readonly string[] AllSources = ["Microsoft.AspNetCore", "Parking.Ingestion", "Parking.Projection", "Parking.Redis"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Event_FromRequestToRedis_IsOneTraceWithTheExpectedParents()
    {
        using var capture = new SpanCapture(AllSources);
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var eventId = Guid.CreateVersion7();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), Ct);
        await ProjectionWorld.DrainAsync(world.Projector(), Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var publish = capture.Single("stream:occupancy publish", eventId);
        var process = capture.Single("stream:occupancy process", eventId);
        var script = Assert.Single(capture.Spans, s => s.OperationName == "occupancy.lua event" && s.ParentSpanId == process.SpanId);
        var request = Assert.Single(capture.Spans, s => s.SpanId == publish.ParentSpanId);

        Assert.Equal("Microsoft.AspNetCore", request.Source.Name);
        Assert.Equal(ActivityKind.Server, request.Kind);
        Assert.Equal(ActivityKind.Producer, publish.Kind);
        Assert.Equal(ActivityKind.Consumer, process.Kind);
        Assert.Equal(publish.SpanId, process.ParentSpanId);
        Assert.Equal(ActivityKind.Client, script.Kind);
        Assert.Equal("redis", script.GetTagItem("db.system.name"));
        Assert.Equal(request.TraceId, publish.TraceId);
        Assert.Equal(request.TraceId, process.TraceId);
        Assert.Equal(request.TraceId, script.TraceId);
    }

    [Fact]
    public async Task ApiHost_RealTelemetryRegistration_ExportsRequestAndIngestionSpans()
    {
        var exported = new List<Activity>();
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        await using var api = world.Api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.ConfigureOpenTelemetryTracerProvider((_, tracing) => tracing.AddInMemoryExporter(exported))));
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", world.Factory.Tokens.Create(["Sensor"]));
        var eventId = Guid.CreateVersion7();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(Snapshot(exported), a => a.Source.Name == "Microsoft.AspNetCore" && a.Kind == ActivityKind.Server);
        Assert.Contains(Snapshot(exported), a => a.Source.Name == "Parking.Ingestion" && Equals(a.GetTagItem("parking.event_id"), eventId.ToString()));
    }

    [Fact]
    public async Task WorkersHost_RealTelemetryRegistration_ExportsProjectionRedisAndRepublishSpans()
    {
        var exported = new List<Activity>();
        await using var world = new ProjectionWorld(postgres, mongo, redis)
        {
            ConfigureWorkers = services => services.ConfigureOpenTelemetryTracerProvider((_, tracing) => tracing.AddInMemoryExporter(exported)),
        };
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var eventId = Guid.CreateVersion7();
        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        await using var services = world.WorkerServices([]);
        _ = services.GetRequiredService<TracerProvider>();
        await ProjectionWorld.DrainAsync(services.GetRequiredService<OccupancyProjector>(), Ct);
        // Put pending back and age it, so the republisher of the Workers host publishes it again.
        await world.Events.UpdateOneAsync(
            new MongoDB.Bson.BsonDocument("_id", new MongoDB.Bson.BsonBinaryData(eventId, MongoDB.Bson.GuidRepresentation.Standard)),
            new MongoDB.Bson.BsonDocument("$set", new MongoDB.Bson.BsonDocument("pending", true)),
            cancellationToken: Ct);
        world.WorkerClock.Advance(TimeSpan.FromSeconds(31));
        await services.GetRequiredService<OccupancyRepublisher>().RepublishAsync(Ct);

        Assert.Contains(Snapshot(exported), a => a.Source.Name == "Parking.Projection" && Equals(a.GetTagItem("parking.event_id"), eventId.ToString()));
        Assert.Contains(Snapshot(exported), a => a.Source.Name == "Parking.Redis" && a.OperationName == "occupancy.lua event");
        Assert.Contains(Snapshot(exported), a => a.Source.Name == "Parking.Ingestion" && Equals(a.GetTagItem("parking.event_id"), eventId.ToString()));
    }

    /// <summary>A copy of what the exporter holds; spans of tests running in parallel may arrive meanwhile.</summary>
    private static Activity[] Snapshot(List<Activity> exported)
    {
        lock (exported)
        {
            return [.. exported];
        }
    }

    /// <summary>Stopped activities of the named sources, collected by a listener that samples everything.</summary>
    private sealed class SpanCapture : IDisposable
    {
        private readonly ConcurrentBag<Activity> spans = [];
        private readonly ActivityListener listener;

        public SpanCapture(string[] sources)
        {
            listener = new ActivityListener
            {
                ShouldListenTo = source => sources.Contains(source.Name),
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = spans.Add,
            };
            ActivitySource.AddActivityListener(listener);
        }

        public IEnumerable<Activity> Spans => spans;

        public Activity Single(string name, Guid eventId) =>
            Assert.Single(spans, s => s.OperationName == name && Equals(s.GetTagItem("parking.event_id"), eventId.ToString()));

        public void Dispose() => listener.Dispose();
    }
}
