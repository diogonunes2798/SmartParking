using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.Application.Diagnostics;
using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// G1 (spec section 12): under load with configuration changes, the consistency window has a P95
/// below 1 s. The window is what the projectors record in <c>parking.consistency.window</c>: for an
/// occupancy event, from the API's <c>receivedAt</c> to the first application in Redis; for a
/// configuration change, from the outbox's <c>occurred_at</c> to the first application. A stale or
/// repeated delivery is not recorded. The test runs the Workers host with its default intervals
/// (the 1 s outbox poll is part of the configuration window) and the API on the real clock. It
/// reports pass or fail against the threshold, never a measured figure: figures come from
/// <c>results/</c> (CLAUDE.md).
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class ConsistencyWindowTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private const int Slots = 20;
    private const int Events = 170;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "G1")]
    public async Task Load_WithConfigurationChanges_ConsistencyWindowP95IsUnderOneSecond()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        using var host = world.BuildHost();
        var windows = new ConcurrentBag<(string Consumer, double Seconds)>();
        using var listener = Listen(host.Services.GetRequiredService<IMeterFactory>(), windows);
        await using var factory = new ApiFactory(postgres, mongo, redis);
        await using var api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", database.AppConnectionString);
            builder.UseSetting("Mongo:Database", world.MongoDatabase);
            builder.UseSetting("Redis:Streams:OccupancyStreamKey", world.OccupancyStream);
            // The test factory fakes the clock; receivedAt must come from the real one.
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(TimeProvider.System));
        });
        await host.StartAsync(Ct);
        try
        {
            var slots = await CreateSlotsAsync(api, factory);
            await RunLoadAsync(api, factory, slots);
            await WaitUntilAppliedAsync(world);
        }
        finally
        {
            await host.StopAsync(Ct);
        }

        var occupancy = windows.Where(w => w.Consumer == "occupancy").Select(w => w.Seconds).ToList();
        var configuration = windows.Where(w => w.Consumer == "configuration").Select(w => w.Seconds).ToList();
        Assert.Equal(Events, occupancy.Count);
        Assert.True(configuration.Count >= Slots, $"{configuration.Count} configuration changes were recorded");
        Assert.True(Percentile95(occupancy) < 1.0, "The occupancy consistency window P95 is not under 1 s.");
        Assert.True(Percentile95(configuration) < 1.0, "The configuration consistency window P95 is not under 1 s.");
    }

    private static MeterListener Listen(IMeterFactory scope, ConcurrentBag<(string, double)> windows)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == TelemetryNames.Meter && instrument.Meter.Scope == scope && instrument.Name == "parking.consistency.window")
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<double>((_, value, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == "consumer")
                {
                    windows.Add(((string)tag.Value!, value));
                }
            }
        });
        listener.Start();
        return listener;
    }

    private static async Task<List<(Guid SlotId, Guid SensorId)>> CreateSlotsAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api, ApiFactory factory)
    {
        using var client = ClientFor(api, factory, "ParkOperator");
        var parkId = await OperatorApi.CreateParkAsync(client, Ct);
        var slots = new List<(Guid, Guid)>();
        for (var i = 0; i < Slots; i++)
        {
            using var slot = await client.PostAsJsonAsync("/api/v1/slots", new { parkId, code = $"G1-{i:D3}", vehicleType = "Car" }, Ct);
            var slotId = (await OperatorApi.CreatedAsync(slot, Ct)).GetProperty("id").GetGuid();
            using var sensor = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.0.0" }, Ct);
            slots.Add((slotId, (await OperatorApi.CreatedAsync(sensor, Ct)).GetProperty("id").GetGuid()));
        }

        return slots;
    }

    /// <summary>17 events per second (the E2 rate) for 10 s, with a configuration change every 8th event.</summary>
    private static async Task RunLoadAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api, ApiFactory factory, List<(Guid SlotId, Guid SensorId)> slots)
    {
        using var sensors = ClientFor(api, factory, "Sensor");
        using var operatorClient = ClientFor(api, factory, "ParkOperator");
        var parks = await operatorClient.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/v1/slots/{slots[0].SlotId}", Ct);
        var parkId = parks.GetProperty("parkId").GetGuid();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000.0 / 17));
        for (var i = 0; i < Events; i++)
        {
            await timer.WaitForNextTickAsync(Ct);
            var (slotId, sensorId) = slots[i % slots.Count];
            var type = i / slots.Count % 2 == 0 ? "occupied" : "free";
            var body = Api.Ingestion.IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, type, Api.Ingestion.IngestionApi.Utc(DateTimeOffset.UtcNow.AddSeconds(-1)));
            using var response = await Api.Ingestion.IngestionApi.PostRawAsync(sensors, body, Ct);
            Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
            if (i % 8 == 7)
            {
                using var update = await operatorClient.PutAsJsonAsync($"/api/v1/slots/{slotId}", new { parkId, code = $"G1-{i % slots.Count:D3}", vehicleType = "Car", isActive = i % 16 != 15 }, Ct);
                Assert.Equal(System.Net.HttpStatusCode.OK, update.StatusCode);
            }
        }
    }

    /// <summary>Waits until every stored event is applied and every outbox message reached the inbox.</summary>
    private static async Task WaitUntilAppliedAsync(DomainWorld world)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var pending = await world.Events().CountDocumentsAsync(new MongoDB.Bson.BsonDocument("pending", true), cancellationToken: Ct);
            var undelivered = await world.UndeliveredOutboxCountAsync(Ct);
            if (pending == 0 && undelivered == 0)
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Not applied within 30 s: {pending} pending events, {undelivered} undelivered outbox messages.");
            await Task.Delay(100, Ct);
        }
    }

    private static HttpClient ClientFor(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> api, ApiFactory factory, string role)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create([role]));
        return client;
    }

    /// <summary>Nearest-rank 95th percentile.</summary>
    private static double Percentile95(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[(int)Math.Ceiling(0.95 * sorted.Count) - 1];
    }
}
