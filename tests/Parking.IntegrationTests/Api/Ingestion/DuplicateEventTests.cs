using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// Spec section 7.1 step 2 and Q8: a repeated eventId is answered 200 with <c>status: duplicate</c>
/// and the stored event stays as first accepted (mongodb.md: stored events are immutable). A
/// MongoDB that does not confirm the insert gets 503 <c>ingestion.unavailable</c>, never 202
/// (failure case 4 of F3-PLAN).
/// </summary>
[Trait("Category", "Integration")]
public sealed class DuplicateEventTests(ApiFactory factory, PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : IClassFixture<ApiFactory>
{
    private const string UnreachableMongo = "mongodb://127.0.0.1:1/?directConnection=true&serverSelectionTimeoutMS=500&connectTimeoutMS=500";

    [Fact]
    public async Task Submit_SameEventTwice_Returns202Then200DuplicateAndStoresOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var body = IngestionApi.EventJson(eventId, sensorId, slotId);

        using var first = await IngestionApi.PostRawAsync(client, body, ct);
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        factory.Clock.Advance(TimeSpan.FromSeconds(10));
        using var second = await IngestionApi.PostRawAsync(client, body, ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var answer = await second.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(eventId, answer.GetProperty("eventId").GetGuid());
        Assert.Equal("duplicate", answer.GetProperty("status").GetString());
        Assert.Equal(1, await CountAsync(eventId, ct));
        Assert.Equal(stored, await IngestionApi.StoredEventAsync(mongo, eventId, ct));
    }

    [Fact]
    public async Task Submit_SameEventIdWithOtherContent_Returns200DuplicateAndKeepsTheFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();

        using var first = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, type: "occupied"), ct);
        using var second = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, type: "free"), ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("occupied", (await IngestionApi.StoredEventAsync(mongo, eventId, ct))!["type"].AsString);
    }

    [Fact]
    public async Task Submit_MongoUnreachable_Returns503Unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        await using var downFactory = new ApiFactory(postgres, mongo, redis);
        await using var down = downFactory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Mongo", UnreachableMongo));
        using var client = down.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", downFactory.Tokens.Create(["Sensor"]));
        var eventId = Guid.CreateVersion7();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "ingestion.unavailable", ct);
        Assert.Null(await IngestionApi.StoredEventAsync(mongo, eventId, ct));
    }

    private Task<long> CountAsync(Guid eventId, CancellationToken ct) =>
        IngestionApi.Collection(mongo, "occupancy_events")
            .CountDocumentsAsync(new BsonDocument("_id", new BsonBinaryData(eventId, GuidRepresentation.Standard)), cancellationToken: ct);
}
