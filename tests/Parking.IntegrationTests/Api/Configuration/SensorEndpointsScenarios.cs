using System.Net;
using System.Net.Http.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>RF-06, sensors: at most one active sensor per slot (spec section 5).</summary>
[Trait("Category", "Integration")]
public abstract class SensorEndpointsScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    [Fact]
    public async Task Create_ValidSensor_Returns201ActiveAndWritesOutbox()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var slotId = await NewSlotAsync(client, ct);

        using var response = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.4.2" }, ct);

        var sensor = await OperatorApi.CreatedAsync(response, ct);
        var id = sensor.GetProperty("id").GetGuid();
        Assert.Equal("Active", sensor.GetProperty("status").GetString());
        Assert.Equal(["created:Sensor:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        if (!factory.PublishesDomainEvents)
        {
            Assert.Equal(0, await OperatorApi.OutboxRowsAsync(postgres, ct));
            return;
        }

        var (type, payload) = Assert.Single(await OperatorApi.OutboxForAsync(postgres, "sensorId", id, ct));
        Assert.Equal("sensors.changed", type);
        Assert.Equal(slotId, payload.GetProperty("slotId").GetGuid());
        Assert.Equal("Active", payload.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Create_UnknownSlot_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/sensors", new { slotId = Guid.CreateVersion7(), model = "magnetic-v1", firmware = "1.4.2" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task Create_SecondActiveSensorOnSlot_Returns409()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var slotId = await NewSlotAsync(client, ct);
        await CreateSensorAsync(client, slotId, ct);

        using var response = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "multi-v2", firmware = "2.0.0" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sensors.slot-has-active-sensor", ct);
    }

    [Fact]
    public async Task Update_DeactivateThenCreateReplacement_BothSucceed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var slotId = await NewSlotAsync(client, ct);
        var old = await CreateSensorAsync(client, slotId, ct);

        using var deactivate = await client.PutAsJsonAsync(
            $"/api/v1/sensors/{old}", new { slotId, model = "magnetic-v1", firmware = "1.4.2", status = "Inactive" }, ct);
        using var replacement = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "multi-v2", firmware = "2.0.0" }, ct);

        var updated = await OperatorApi.OkAsync(deactivate, ct);
        Assert.Equal("Inactive", updated.GetProperty("status").GetString());
        Assert.Equal(2, updated.GetProperty("version").GetInt64());
        await OperatorApi.CreatedAsync(replacement, ct);
    }

    [Fact]
    public async Task Update_UnknownSensor_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var slotId = await NewSlotAsync(client, ct);

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/sensors/{Guid.CreateVersion7()}", new { slotId, model = "m", firmware = "f", status = "Active" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task Create_BlankModel_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/sensors", new { slotId = Guid.CreateVersion7(), model = "", firmware = "1.0" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Theory]
    [InlineData("magnetic\0v1", "1.0")]
    [InlineData("magnetic-v1", "1\00")]
    public async Task Create_TextWithNul_Returns400ValidationFailed(string model, string firmware)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId = Guid.CreateVersion7(), model, firmware }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task List_BySlot_ReturnsItsSensors()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var slotId = await NewSlotAsync(client, ct);
        var sensorId = await CreateSensorAsync(client, slotId, ct);

        using var response = await client.GetAsync($"/api/v1/sensors?slotId={slotId}", ct);

        var sensors = await OperatorApi.OkAsync(response, ct);
        Assert.Equal([sensorId], sensors.EnumerateArray().Select(sensor => sensor.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task List_WithoutSlotId_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync("/api/v1/sensors", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Get_UnknownSensor_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync($"/api/v1/sensors/{Guid.CreateVersion7()}", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    private static async Task<Guid> NewSlotAsync(HttpClient client, CancellationToken ct) =>
        await SlotEndpointsTests.CreateSlotAsync(client, await OperatorApi.CreateParkAsync(client, ct), "S-001", ct);

    private static async Task<Guid> CreateSensorAsync(HttpClient client, Guid slotId, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/sensors", new { slotId, model = "magnetic-v1", firmware = "1.4.2" }, ct);
        return (await OperatorApi.CreatedAsync(response, ct)).GetProperty("id").GetGuid();
    }
}
