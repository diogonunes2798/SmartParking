using System.Net;
using System.Net.Http.Json;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary>The 404 and 409 answers of the session endpoints (spec sections 8 and 9; F2-CODES).</summary>
[Trait("Category", "Integration")]
public abstract class SessionRuleScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    private DateTimeOffset Start => factory.Clock.GetUtcNow();

    [Fact]
    public async Task Open_SlotWithOpenSession_Returns409SlotAlreadyOccupied()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        await SessionApi.OpenedAsync(world.Driver, world.SlotId, Start.AddHours(1), ct);
        var other = await Driver.CreateAsync(factory, postgres, ct);

        using var response = await SessionApi.OpenAsync(other, world.SlotId, Start.AddHours(1), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.slot-already-occupied", ct);
    }

    [Fact]
    public async Task Open_VehicleWithOpenSession_Returns409VehicleAlreadyParked()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        await SessionApi.OpenedAsync(world.Driver, world.SlotId, Start.AddHours(1), ct);
        var otherSlot = await world.AnotherSlotAsync(factory, ct);

        using var response = await SessionApi.OpenAsync(world.Driver, otherSlot, Start.AddHours(1), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.vehicle-already-parked", ct);
    }

    [Fact]
    public async Task Open_ZoneWithoutTariff_Returns409NoTariff()
    {
        var ct = TestContext.Current.CancellationToken;
        SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct, withTariff: false);

        using var response = await SessionApi.OpenAsync(world.Driver, world.SlotId, Start.AddHours(1), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.no-tariff", ct);
    }

    [Fact]
    public async Task Open_InactiveSlot_Returns409SlotInactive()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        using var operatorClient = Configuration.OperatorApi.Client(factory);
        using (var deactivated = await operatorClient.PutAsJsonAsync(
            $"/api/v1/slots/{world.SlotId}", new { parkId = world.ParkId, code = "OFF-1", vehicleType = "Car", isActive = false }, ct))
        {
            Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        }

        using var response = await SessionApi.OpenAsync(world.Driver, world.SlotId, Start.AddHours(1), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.slot-inactive", ct);
    }

    [Fact]
    public async Task Open_UnknownSlot_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);

        using var response = await SessionApi.OpenAsync(world.Driver, Guid.CreateVersion7(), Start.AddHours(1), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task Open_VehicleOfAnotherDriver_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        var other = await Driver.CreateAsync(factory, postgres, ct);

        using var response = await world.Driver.Client.PostAsJsonAsync(
            "/api/v1/sessions", new { slotId = world.SlotId, vehicleId = other.VehicleId, plannedEndAt = Start.AddHours(1) }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
    }

    [Fact]
    public async Task Open_PlannedEndNotAfterNow_Returns400ValidationFailed()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);

        using var response = await SessionApi.OpenAsync(world.Driver, world.SlotId, Start, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }

    [Fact]
    public async Task Open_WithoutDriverRole_Returns403()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        using var client = Configuration.OperatorApi.Client(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/sessions", new { slotId = world.SlotId, vehicleId = world.Driver.VehicleId, plannedEndAt = Start.AddHours(1) }, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden", ct);
    }

    [Fact]
    public async Task Extend_ToEarlierEnd_Returns409InvalidExtension()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, Start.AddHours(2), ct);

        using var response = await SessionApi.ExtendAsync(world.Driver, id, Start.AddHours(1), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.invalid-extension", ct);
    }

    [Fact]
    public async Task Close_ClosedSession_Returns409InvalidState()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, Start.AddHours(2), ct);
        (await SessionApi.CloseAsync(world.Driver, id, null, ct)).Dispose();

        using var response = await SessionApi.CloseAsync(world.Driver, id, null, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.invalid-state", ct);
    }

    [Fact]
    public async Task Pay_OpenSession_Returns409InvalidState()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, Start.AddHours(2), ct);

        using var response = await SessionApi.PayAsync(world.Driver, id, world.Driver.PaymentMethodId, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Conflict, "sessions.invalid-state", ct);
    }

    [Fact]
    public async Task Pay_PaymentMethodOfAnotherDriver_Returns404AndKeepsClosed()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await WorldAsync(ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, Start.AddHours(2), ct);
        (await SessionApi.CloseAsync(world.Driver, id, null, ct)).Dispose();
        var other = await Driver.CreateAsync(factory, postgres, ct);

        using var response = await SessionApi.PayAsync(world.Driver, id, other.PaymentMethodId, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found", ct);
        Assert.Equal(0, await SessionApi.PaymentsAsync(postgres, id, ct));
    }

    private async Task<DriverWorld> WorldAsync(CancellationToken ct)
    {
        SessionClock.Start(factory);
        return await DriverWorld.CreateAsync(factory, postgres, ct);
    }
}
