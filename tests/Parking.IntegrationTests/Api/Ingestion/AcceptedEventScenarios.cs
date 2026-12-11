using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// The accepted path of spec section 7.1 up to the MongoDB insert (F3 step 4, decision 1a):
/// a valid event is enriched with park and zone, stored with <c>pending: true</c> and answered 202.
/// Duplicates, write concern and 503 are covered in step 5.
/// </summary>
[Trait("Category", "Integration")]
public abstract class AcceptedEventScenarios(ApiFactory factory)
{
    private readonly IIngestionLog log = factory.IngestionLog;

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

        var stored = await log.FindAsync(eventId, ct);
        Assert.NotNull(stored);
        Assert.Equal((sensorId, slotId, parkId, zoneId), (stored.SensorId, stored.SlotId, stored.ParkId, stored.ZoneId));
        Assert.Equal("occupied", stored.Type);
        Assert.Equal(occurredUtc.UtcDateTime, stored.OccurredAt);
        Assert.Equal(receivedAt.UtcDateTime, stored.ReceivedAt, TimeSpan.FromMilliseconds(1));
        Assert.Equal("magnetic-v1", stored.SensorType);
        using var metadata = JsonDocument.Parse(stored.MetadataJson!);
        Assert.Equal(18.2, metadata.RootElement.GetProperty("temperatureC").GetDouble());
        await AssertStoredByVariantAsync(eventId, ct);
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
        Assert.Equal(occurredUtc.UtcDateTime, (await log.FindAsync(eventId, ct))!.OccurredAt);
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
        Assert.Equal("free", (await log.FindAsync(eventId, ct))!.Type);
        await AssertStoredByVariantAsync(eventId, ct);
    }

    /// <summary>What a stored event also carries in one variant only.</summary>
    protected virtual Task AssertStoredByVariantAsync(Guid eventId, CancellationToken ct) => Task.CompletedTask;

    private static DateTimeOffset Milliseconds(DateTimeOffset instant) =>
        new(instant.UtcTicks - (instant.UtcTicks % TimeSpan.TicksPerMillisecond), TimeSpan.Zero);
}
