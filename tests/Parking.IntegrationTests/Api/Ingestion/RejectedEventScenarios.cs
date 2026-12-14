using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// A4 (spec section 12): missing fields, invalid types or malformed JSON are rejected, recorded in
/// rejected_events and have no effect on the state. Unknown slots and inactive sensors are
/// rejected the same way with their own codes (Q11, F3-D1).
/// </summary>
[Trait("Category", "Integration")]
public abstract class RejectedEventScenarios(ApiFactory factory)
{
    /// <summary>The factory, for the facts of one variant.</summary>
    protected ApiFactory Api => factory;

    private readonly IIngestionLog log = factory.IngestionLog;

    public static TheoryData<string> RequiredFields => ["eventId", "sensorId", "slotId", "type", "occurredAt"];

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_MalformedJson_Returns400AndRecordsBody()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = IngestionApi.SensorClient(factory);
        var body = $$"""{"eventId":"{{Guid.CreateVersion7()}}","sensorId":""";

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        var rejection = await SingleRejectionAsync(body, ct);
        Assert.Equal("validation-failed", rejection.Code);
        Assert.Equal(body.Length, rejection.BodyLength);
        Assert.False(rejection.Truncated);
        Assert.True(rejection.HasReceivedAt);
    }

    [Theory]
    [Trait("Scenario", "A4")]
    [MemberData(nameof(RequiredFields))]
    public async Task Submit_MissingRequiredField_Returns400WithFieldErrorAndNoEffect(string field)
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(IngestionApi.EventJson(eventId, sensorId, slotId))!;
        json.Remove(field);
        var body = JsonSerializer.Serialize(json);

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        var problem = await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Contains(field, (await SingleRejectionAsync(body, ct)).ErrorFields);
        await AssertNoEffectAsync(eventId, slotId, ct);
    }

    [Theory]
    [Trait("Scenario", "A4")]
    [InlineData("eventId", "123")]
    [InlineData("eventId", "\"not-a-guid\"")]
    [InlineData("type", "\"parked\"")]
    [InlineData("type", "\"OCCUPIED\"")]
    [InlineData("occurredAt", "\"yesterday\"")]
    [InlineData("occurredAt", "\"2027-01-04T09:15:00\"")]
    [InlineData("occurredAt", "42")]
    [InlineData("sensorType", "17")]
    // PostgreSQL text cannot hold a NUL, so no variant accepts one.
    [InlineData("sensorType", "\"a\\u0000b\"")]
    [InlineData("metadata", "\"text\"")]
    [InlineData("metadata", "[1,2]")]
    public async Task Submit_InvalidType_Returns400AndRecordsWithNoEffect(string field, string value)
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var json = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(IngestionApi.EventJson(eventId, sensorId, slotId))!;
        json[field] = JsonDocument.Parse(value).RootElement;
        var body = JsonSerializer.Serialize(json);

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        var problem = await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), $"errors should name {field}: {problem}");
        Assert.Equal("validation-failed", (await SingleRejectionAsync(body, ct)).Code);
        await AssertNoEffectAsync(eventId, slotId, ct);
    }

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_OccurredAtBeyondClockSkew_Returns400()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var future = factory.Clock.GetUtcNow().AddMinutes(6).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
        var body = IngestionApi.EventJson(eventId, sensorId, slotId, occurredAt: future);

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        var problem = await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        Assert.True(problem.GetProperty("errors").TryGetProperty("occurredAt", out _));
        await SingleRejectionAsync(body, ct);
        await AssertNoEffectAsync(eventId, slotId, ct);
    }

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_UnknownSlot_Returns400UnknownSlotAndRecords()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = IngestionApi.SensorClient(factory);
        var (eventId, slotId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var body = IngestionApi.EventJson(eventId, Guid.CreateVersion7(), slotId);

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "ingestion.unknown-slot", ct);
        Assert.Equal("ingestion.unknown-slot", (await SingleRejectionAsync(body, ct)).Code);
        await AssertNoEffectAsync(eventId, slotId, ct);
    }

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_SensorOfAnotherSlot_Returns400SensorNotActiveAndRecords()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, _) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        var (_, _, _, otherSensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var body = IngestionApi.EventJson(eventId, otherSensorId, slotId);

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "ingestion.sensor-not-active", ct);
        Assert.Equal("ingestion.sensor-not-active", (await SingleRejectionAsync(body, ct)).Code);
        await AssertNoEffectAsync(eventId, slotId, ct);
    }

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_DeactivatedSensor_Returns400SensorNotActive()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(factory, ct);
        using var operatorClient = Configuration.OperatorApi.Client(factory);
        using (var update = await operatorClient.PutAsJsonAsync($"/api/v1/sensors/{sensorId}", new { slotId, model = "magnetic-v1", firmware = "1.0.0", status = "Inactive" }, ct))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        }

        using var client = IngestionApi.SensorClient(factory);
        var eventId = Guid.CreateVersion7();
        var body = IngestionApi.EventJson(eventId, sensorId, slotId);

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "ingestion.sensor-not-active", ct);
        await AssertNoEffectAsync(eventId, slotId, ct);
    }

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_BodyOver64KiB_Returns400AndRecordsTruncatedBody()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = IngestionApi.SensorClient(factory);
        var marker = Guid.CreateVersion7().ToString();
        var body = $$"""{"marker":"{{marker}}","padding":"{{new string('x', 70_000)}}"}""";

        using var response = await IngestionApi.PostRawAsync(client, body, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        var rejection = Assert.Single(await log.RejectionsAsync("{\"marker\":\"" + marker + "\"", ct));
        Assert.True(rejection.Truncated);
        Assert.Equal(16 * 1024, rejection.Body.Length);
        Assert.True(rejection.BodyLength > 64 * 1024);
    }

    [Fact]
    public async Task Submit_WithoutSensorRole_Returns403()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = Configuration.OperatorApi.Client(factory, "Driver");

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden", ct);
    }

    /// <summary>No stored event, no stream entry for it and no slot state in Redis.</summary>
    private async Task<LoggedRejection> SingleRejectionAsync(string body, CancellationToken ct) =>
        Assert.Single(await log.RejectionsAsync(body, ct), rejection => rejection.Body == body);

    private async Task AssertNoEffectAsync(Guid eventId, Guid slotId, CancellationToken ct)
    {
        Assert.Null(await log.FindAsync(eventId, ct));
        Assert.False(await log.TouchedStateAsync(eventId, slotId, ct));
    }
}
