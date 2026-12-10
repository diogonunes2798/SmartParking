using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using MongoDB.Bson;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// Spec section 7.1 step 3: an accepted event is added to stream:occupancy with the traceparent of
/// the publishing span; a duplicate is not published (Q8); a Redis failure does not undo the
/// acceptance, and the event keeps <c>pending: true</c> for the republisher (failure case 6).
/// </summary>
[Trait("Category", "Integration")]
public sealed class StreamPublicationTests(ApiFactory factory, PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : IClassFixture<ApiFactory>, IDisposable
{
    private const string Stream = "stream:occupancy";
    private const string UnreachableRedis = "127.0.0.1:1,connectTimeout=500,abortConnect=false";

    private readonly ConcurrentBag<Activity> publishSpans = [];
    private readonly ActivityListener listener = new()
    {
        ShouldListenTo = source => source.Name is "Parking.Ingestion" or "Microsoft.AspNetCore",
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
    };

    [Fact]
    public async Task Submit_ValidEvent_AddsStreamEntryWithTraceparentOfPublishSpan()
    {
        var ct = TestContext.Current.CancellationToken;
        StartListening();
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, type: "free"), ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var entry = Assert.Single(await EntriesForAsync(eventId));
        var stored = (await IngestionApi.StoredEventAsync(mongo, eventId, ct))!;
        Assert.Equal(slotId.ToString(), Field(entry, "slotId"));
        Assert.Equal("free", Field(entry, "type"));
        Assert.Equal(EpochMs(stored["occurredAt"]), long.Parse(Field(entry, "occurredAt"), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(EpochMs(stored["receivedAt"]), long.Parse(Field(entry, "receivedAt"), System.Globalization.CultureInfo.InvariantCulture));

        var span = Assert.Single(publishSpans, s => Equals(s.GetTagItem("parking.event_id"), eventId.ToString()));
        Assert.Equal(ActivityKind.Producer, span.Kind);
        Assert.NotEqual(default, span.ParentSpanId);
        Assert.Equal(span.Id, Field(entry, "traceparent"));
        var traceparent = Field(entry, "traceparent");
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(traceparent, "^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$"), $"traceparent was '{traceparent}'");
    }

    [Fact]
    public async Task Submit_Duplicate_IsNotPublishedAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var body = IngestionApi.EventJson(eventId, sensorId, slotId);

        using var first = await IngestionApi.PostRawAsync(client, body, ct);
        using var second = await IngestionApi.PostRawAsync(client, body, ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(await EntriesForAsync(eventId));
    }

    [Fact]
    public async Task Submit_RedisUnreachable_Returns202QuicklyAndKeepsPending()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        await using var downFactory = new ApiFactory(postgres, mongo, redis);
        await using var down = downFactory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Redis", UnreachableRedis));
        using var client = down.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", downFactory.Tokens.Create(["Sensor"]));
        // The first request of a new host also pays for its start (connections, compiled code), which under the load of
        // the whole suite has taken seconds. The measured request is the second: what an unreachable Redis costs it.
        using (var warmUp = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(Guid.CreateVersion7(), sensorId, slotId), ct))
        {
            Assert.Equal(HttpStatusCode.Accepted, warmUp.StatusCode);
        }

        var eventId = Guid.CreateVersion7();
        var watch = Stopwatch.StartNew();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), ct);

        watch.Stop();
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"202 took {watch.Elapsed}; the publish timeout is 1 s");
        Assert.True((await IngestionApi.StoredEventAsync(mongo, eventId, ct))!["pending"].AsBoolean);
        Assert.Empty(await EntriesForAsync(eventId));
    }

    public void Dispose() => listener.Dispose();

    private void StartListening()
    {
        listener.ActivityStopped = activity =>
        {
            if (activity.Source.Name == "Parking.Ingestion")
            {
                publishSpans.Add(activity);
            }
        };
        ActivitySource.AddActivityListener(listener);
    }

    private async Task<List<StreamEntry>> EntriesForAsync(Guid eventId)
    {
        var entries = await redis.Connection.GetDatabase().StreamRangeAsync(Stream);
        return [.. entries.Where(entry => Field(entry, "eventId") == eventId.ToString())];
    }

    private static string Field(StreamEntry entry, string name) =>
        entry.Values.SingleOrDefault(value => value.Name == name).Value.ToString();

    private static long EpochMs(BsonValue value) => new DateTimeOffset(value.ToUniversalTime()).ToUnixTimeMilliseconds();
}
