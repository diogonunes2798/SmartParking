using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary>
/// Scenario B1 (spec section 12): open, extend, close and pay; Open, then Closed, then Paid,
/// each change committed with its audit entry and outbox message (spec section 9, Q2, Q3).
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "B1")]
public abstract class SessionLifecycleScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    [Fact]
    public async Task Lifecycle_B1_OpenExtendCloseAndPay_MovesOpenClosedPaid()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var driver = world.Driver;

        using var opened = await SessionApi.OpenAsync(driver, world.SlotId, start.AddHours(1), ct);
        var session = await OperatorApi.CreatedAsync(opened, ct);
        var id = session.GetProperty("id").GetGuid();
        Assert.Equal("Open", session.GetProperty("status").GetString());
        Assert.Equal(world.TariffId, session.GetProperty("tariffId").GetGuid());
        Assert.Equal(start, session.GetProperty("startedAt").GetDateTimeOffset());

        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        using var extended = await SessionApi.ExtendAsync(driver, id, start.AddHours(3), ct);
        Assert.Equal(start.AddHours(3), (await OperatorApi.OkAsync(extended, ct)).GetProperty("plannedEndAt").GetDateTimeOffset());

        factory.Clock.Advance(TimeSpan.FromMinutes(60));
        using var closed = await SessionApi.CloseAsync(driver, id, paymentMethodId: null, ct);
        var closedBody = await OperatorApi.OkAsync(closed, ct);
        Assert.Equal("Closed", closedBody.GetProperty("status").GetString());
        Assert.Equal(start.AddMinutes(90), closedBody.GetProperty("endedAt").GetDateTimeOffset());
        Assert.Equal(3.00m, closedBody.GetProperty("amount").GetDecimal());   // 2.00 EUR/h x 90 min
        Assert.Equal(0, await SessionApi.PaymentsAsync(postgres, id, ct));

        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        using var paid = await SessionApi.PayAsync(driver, id, driver.PaymentMethodId, ct);
        Assert.Equal("Paid", (await OperatorApi.OkAsync(paid, ct)).GetProperty("status").GetString());

        using var read = await driver.Client.GetAsync($"/api/v1/sessions/{id}", ct);
        var final = await OperatorApi.OkAsync(read, ct);
        Assert.Equal("Paid", final.GetProperty("status").GetString());
        Assert.Equal(3.00m, final.GetProperty("amount").GetDecimal());
        Assert.Equal(1, await SessionApi.PaymentsAsync(postgres, id, ct));
        Assert.Equal(
            ["opened:ParkingSession:true", "extended:ParkingSession:true", "closed:ParkingSession:true", "paid:ParkingSession:true"],
            await OperatorApi.AuditActionsAsync(postgres, id, ct));
        Assert.Equal(
            factory.Published("sessions.opened", "sessions.extended", "sessions.closed", "sessions.paid"),
            await SessionApi.OutboxTypesAsync(postgres, id, ct));
        Assert.Equal(factory.RevenueWrittenByCommand(1), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
    }

    [Fact]
    public async Task Close_B1_WithPayment_PaysInOneCommand()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(1), ct);
        factory.Clock.Advance(TimeSpan.FromHours(25));

        using var response = await SessionApi.CloseAsync(world.Driver, id, world.Driver.PaymentMethodId, ct);

        var body = await OperatorApi.OkAsync(response, ct);
        Assert.Equal("Paid", body.GetProperty("status").GetString());
        Assert.Equal(17.00m, body.GetProperty("amount").GetDecimal());       // Q3: 15.00 + 2.00
        Assert.Equal(1, await SessionApi.PaymentsAsync(postgres, id, ct));
        Assert.Equal(["opened:ParkingSession:true", "closed:ParkingSession:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        Assert.Equal(factory.Published("sessions.opened", "sessions.closed", "sessions.paid"), await SessionApi.OutboxTypesAsync(postgres, id, ct));
        Assert.Equal(factory.RevenueWrittenByCommand(1), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
    }

    [Fact]
    public async Task Close_B1_WithoutBody_ClosesWithoutPayment()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(1), ct);

        using var response = await world.Driver.Client.PostAsync($"/api/v1/sessions/{id}/close", content: null, ct);

        Assert.Equal("Closed", (await OperatorApi.OkAsync(response, ct)).GetProperty("status").GetString());
        Assert.Equal(0, await SessionApi.PaymentsAsync(postgres, id, ct));
    }

    [Fact]
    public async Task Get_B1_SessionOfAnotherDriver_Returns404()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(1), ct);
        var stranger = await Driver.CreateAsync(factory, postgres, ct);

        using var read = await stranger.Client.GetAsync($"/api/v1/sessions/{id}", ct);
        using var close = await SessionApi.CloseAsync(stranger, id, null, ct);

        await ProblemAssertions.AssertProblemAsync(read, HttpStatusCode.NotFound, "not-found", ct);
        await ProblemAssertions.AssertProblemAsync(close, HttpStatusCode.NotFound, "not-found", ct);
    }
}
