using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Diagnostics;
using Parking.Application.Projection;
using Parking.IntegrationTests.Api.Ingestion;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;
using StackExchange.Redis;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// What the consistency window counts (G1, F3 step 12b): the first application of a change, once. A
/// repeated or stale delivery arrives long after the state was visible and would pull the P95 down.
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class ConsistencyWindowRecordingTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Occupancy_EventDeliveredAgainAndOlderEvent_RecordedOnlyOnce()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(world.Factory, Ct);
        await world.ConfigureAsync(parkId, zoneId, slotId, Ct);
        using var client = world.SensorClient();
        var now = world.Factory.Clock.GetUtcNow();
        await using var services = world.WorkerServices([]);
        using var listener = Listen(services.GetRequiredService<IMeterFactory>(), out var windows);
        var projector = services.GetRequiredService<OccupancyProjector>();

        await Post(client, sensorId, slotId, "occupied", now.AddMinutes(-1));
        await ProjectionWorld.DrainAsync(projector, Ct);
        var first = windows.ToArray();
        foreach (var entry in await world.Redis.StreamRangeAsync(world.StreamKey))
        {
            await world.Redis.StreamAddAsync(world.StreamKey, entry.Values);
        }

        await Post(client, sensorId, slotId, "free", now.AddMinutes(-2));
        await ProjectionWorld.DrainAsync(projector, Ct);

        Assert.Equal(["occupancy"], first.Select(w => w.Consumer));
        // The repeated entry (duplicate) and the older event (stale) added nothing.
        Assert.Equal(first, windows.ToArray());
    }

    [Fact]
    public async Task Configuration_MessageDeliveredAgainAndOlderVersion_RecordedOnlyOnce()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        using var listener = Listen(world.Workers.GetRequiredService<IMeterFactory>(), out var windows);
        var (parkId, zoneId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var now = world.Clock.GetUtcNow();
        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 2, zoneId, now));
        await world.PublishAsync(Ct);
        await world.DrainProjectorAsync(Ct);
        var first = windows.ToArray();
        foreach (var entry in await world.Redis.StreamRangeAsync(world.DomainStream))
        {
            await world.Redis.StreamAddAsync(world.DomainStream, entry.Values);
        }

        await world.EnqueueAsync(Ct, DomainWorld.Park(parkId, 1, zoneId, now.AddSeconds(1)));
        await world.PublishAsync(Ct);
        await world.DrainProjectorAsync(Ct);

        Assert.Equal(["configuration"], first.Select(w => w.Consumer));
        // The repeated message and the older version (stale) added nothing.
        Assert.Equal(first, windows.ToArray());
    }

    private static async Task Post(HttpClient client, Guid sensorId, Guid slotId, string type, DateTimeOffset at)
    {
        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId, type, IngestionApi.Utc(at)), Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    private static MeterListener Listen(IMeterFactory scope, out ConcurrentQueue<(string Consumer, double Seconds)> windows)
    {
        var recorded = new ConcurrentQueue<(string, double)>();
        windows = recorded;
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == TelemetryNames.Meter && instrument.Meter.Scope == scope && instrument.Name == ConsistencyMetrics.WindowName)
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
                    recorded.Enqueue(((string)tag.Value!, value));
                }
            }
        });
        listener.Start();
        return listener;
    }
}
