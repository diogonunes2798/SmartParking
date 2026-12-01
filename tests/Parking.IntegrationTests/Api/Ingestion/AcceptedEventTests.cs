using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MongoDB.Bson;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// The accepted path of spec section 7.1 up to the MongoDB insert (F3 step 4, decision 1a):
/// a valid event is enriched with park and zone, stored with <c>pending: true</c> and answered 202.
/// Duplicates, write concern and 503 are covered in step 5.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AcceptedEventTests(ApiFactory factory, MongoFixture mongo) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Submit_ValidEvent_Returns202AndStoresEnrichedPendingEvent()
    {
        var ct = TestContext.Current.CancellationToken;
        var (parkId, zoneId, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var receivedAt = factory.Clock.GetUtcNow();
        var occurredUtc = Milliseconds(receivedAt.AddMinutes(-10));
        var occurredAt = occurredUtc.ToOffset(TimeSpan.FromHours(1)).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", System.Globalization.CultureInfo.InvariantCulture);

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, occurredAt: occurredAt), ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(eventId, body.GetProperty("eventId").GetGuid());
        Assert.Equal("accepted", body.GetProperty("status").GetString());

        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        Assert.NotNull(stored);
        Assert.Equal(new BsonBinaryData(sensorId, GuidRepresentation.Standard), stored["sensorId"]);
        Assert.Equal(new BsonBinaryData(slotId, GuidRepresentation.Standard), stored["slotId"]);
        Assert.Equal(new BsonBinaryData(parkId, GuidRepresentation.Standard), stored["parkId"]);
        Assert.Equal(new BsonBinaryData(zoneId, GuidRepresentation.Standard), stored["zoneId"]);
        Assert.Equal("occupied", stored["type"].AsString);
        Assert.Equal(occurredUtc.UtcDateTime, stored["occurredAt"].ToUniversalTime());
        Assert.Equal(receivedAt.UtcDateTime, stored["receivedAt"].ToUniversalTime(), TimeSpan.FromMilliseconds(1));
        Assert.Equal("magnetic-v1", stored["sensorType"].AsString);
        Assert.Equal(18.2, stored["metadata"]["temperatureC"].ToDouble());
        Assert.True(stored["pending"].AsBoolean);
        Assert.False(stored.Contains("expireAt"));
    }

    [Fact]
    public async Task Submit_SubMillisecondInstant_StoresMillisecondPrecision()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var occurredUtc = Milliseconds(factory.Clock.GetUtcNow().AddMinutes(-10));
        var sevenDigits = occurredUtc.AddTicks(9999).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", System.Globalization.CultureInfo.InvariantCulture);

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId, occurredAt: sevenDigits), ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        Assert.Equal(occurredUtc.UtcDateTime, stored!["occurredAt"].ToUniversalTime());
    }

    [Fact]
    public async Task Submit_WithoutOptionalFields_Returns202()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var occurredAt = IngestionApi.Utc(factory.Clock.GetUtcNow().AddMinutes(-1));
        var body = $$"""{"eventId":"{{eventId}}","sensorId":"{{sensorId}}","slotId":"{{slotId}}","type":"free","occurredAt":"{{occurredAt}}","firmwareChannel":"beta"}""";

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        Assert.Equal("free", stored!["type"].AsString);
        Assert.False(stored.Contains("firmwareChannel"));
    }

    private static DateTimeOffset Milliseconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
}
