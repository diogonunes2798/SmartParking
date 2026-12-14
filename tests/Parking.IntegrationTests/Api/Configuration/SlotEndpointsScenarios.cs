using System.Net;
using System.Net.Http.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary>RF-06, slots: code unique per park; slots.changed carries the park's zone.</summary>
[Trait("Category", "Integration")]
public abstract class SlotEndpointsScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    [Fact]
    public async Task Create_ValidSlot_Returns201AndOutboxCarriesParkZone()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var parkId = await OperatorApi.CreateParkAsync(client, ct, zoneId);

        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId, code = "A-001", vehicleType = "Car" }, ct);

        var slot = await OperatorApi.CreatedAsync(response, ct);
        var id = slot.GetProperty("id").GetGuid();
        Assert.Equal(parkId, slot.GetProperty("parkId").GetGuid());
        Assert.Equal("A-001", slot.GetProperty("code").GetString());
        Assert.Equal("Car", slot.GetProperty("vehicleType").GetString());
        Assert.True(slot.GetProperty("isActive").GetBoolean());
        Assert.Equal(1, slot.GetProperty("version").GetInt64());
        Assert.Equal(["created:ParkingSlot:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        if (!factory.PublishesDomainEvents)
        {
            Assert.Equal(0, await OperatorApi.OutboxRowsAsync(postgres, ct));
            return;
        }

        var (type, payload) = Assert.Single(await OperatorApi.OutboxForAsync(postgres, "slotId", id, ct));
        Assert.Equal("slots.changed", type);
        Assert.Equal(zoneId, payload.GetProperty("zoneId").GetGuid());
        Assert.Equal(parkId, payload.GetProperty("parkId").GetGuid());
    }

    [Fact]
    public async Task Create_UnknownPark_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId = Guid.CreateVersion7(), code = "A-001", vehicleType = "Car" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task Create_DuplicateCodeInPark_Returns409DuplicateCode()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var parkId = await OperatorApi.CreateParkAsync(client, ct);
        await CreateSlotAsync(client, parkId, "A-001", ct);

        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId, code = "A-001", vehicleType = "Van" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "slots.duplicate-code", ct);
    }

    [Fact]
    public async Task Create_SameCodeInAnotherPark_Returns201()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        await CreateSlotAsync(client, await OperatorApi.CreateParkAsync(client, ct), "A-001", ct);
        var otherPark = await OperatorApi.CreateParkAsync(client, ct);

        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId = otherPark, code = "A-001", vehicleType = "Car" }, ct);

        await OperatorApi.CreatedAsync(response, ct);
    }

    [Fact]
    public async Task Create_BlankCode_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId = Guid.CreateVersion7(), code = "", vehicleType = "Car" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Create_CodeWithNul_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId = Guid.CreateVersion7(), code = "A\01", vehicleType = "Car" }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    /// <summary>The order of the relational variants' collation: case and hyphens do not come first.</summary>
    [Fact]
    public async Task List_ByPark_OrdersByCodeAlikeInTheThreeVariants()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var parkId = await OperatorApi.CreateParkAsync(client, ct);
        foreach (var code in new[] { "B1", "A-2", "a1", "b-1", "A-10", "A1" })
        {
            await CreateSlotAsync(client, parkId, code, ct);
        }

        using var response = await client.GetAsync($"/api/v1/slots?parkId={parkId}", ct);

        var slots = await OperatorApi.OkAsync(response, ct);
        Assert.Equal(
            ["a1", "A1", "A-10", "A-2", "b-1", "B1"],
            slots.EnumerateArray().Select(slot => slot.GetProperty("code").GetString()!));
    }

    [Fact]
    public async Task Update_MoveAndDeactivate_Returns200AndOutboxCarriesNewZone()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var id = await CreateSlotAsync(client, await OperatorApi.CreateParkAsync(client, ct), "A-001", ct);
        var newZone = Guid.CreateVersion7();
        var newPark = await OperatorApi.CreateParkAsync(client, ct, newZone);

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/slots/{id}", new { parkId = newPark, code = "B-007", vehicleType = "Motorcycle", isActive = false }, ct);

        var slot = await OperatorApi.OkAsync(response, ct);
        Assert.Equal(newPark, slot.GetProperty("parkId").GetGuid());
        Assert.False(slot.GetProperty("isActive").GetBoolean());
        Assert.Equal(2, slot.GetProperty("version").GetInt64());
        if (!factory.PublishesDomainEvents)
        {
            Assert.Equal(0, await OperatorApi.OutboxRowsAsync(postgres, ct));
            return;
        }

        var last = (await OperatorApi.OutboxForAsync(postgres, "slotId", id, ct))[^1].Payload;
        Assert.Equal(newZone, last.GetProperty("zoneId").GetGuid());
        Assert.Equal(2, last.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Update_UnknownSlot_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var parkId = await OperatorApi.CreateParkAsync(client, ct);

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/slots/{Guid.CreateVersion7()}", new { parkId, code = "A-001", vehicleType = "Car", isActive = true }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task List_ByPark_ReturnsOnlyThatParksSlots()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);
        var parkId = await OperatorApi.CreateParkAsync(client, ct);
        var first = await CreateSlotAsync(client, parkId, "A-001", ct);
        var second = await CreateSlotAsync(client, parkId, "A-002", ct);
        await CreateSlotAsync(client, await OperatorApi.CreateParkAsync(client, ct), "A-001", ct);

        using var response = await client.GetAsync($"/api/v1/slots?parkId={parkId}", ct);

        var slots = await OperatorApi.OkAsync(response, ct);
        Assert.Equal([first, second], slots.EnumerateArray().Select(slot => slot.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task List_WithoutParkId_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync("/api/v1/slots", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Get_UnknownSlot_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = OperatorApi.Client(factory);

        using var response = await client.GetAsync($"/api/v1/slots/{Guid.CreateVersion7()}", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    internal static async Task<Guid> CreateSlotAsync(HttpClient client, Guid parkId, string code, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/slots", new { parkId, code, vehicleType = "Car" }, ct);
        return (await OperatorApi.CreatedAsync(response, ct)).GetProperty("id").GetGuid();
    }
}
