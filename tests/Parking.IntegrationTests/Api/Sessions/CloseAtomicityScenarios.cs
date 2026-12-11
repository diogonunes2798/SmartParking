using System.Net;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary>
/// Scenario B2 (spec section 12): a failure between the calculation and the payment's record
/// rolls the close back completely. The failure is a deferred trigger on core.payments that
/// exists only in the test database (<see cref="PostgresFixture.FailPaymentsOfAsync"/>): it fires
/// at commit, after the session update, the payment, the audit entry and the outbox rows were written.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "B2")]
public abstract class CloseAtomicityScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    [Fact]
    public async Task CloseWithPayment_B2_FailureAtCommit_RollsBackCompletely()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(1), ct);
        var versionBefore = await XminAsync(id, ct);
        await postgres.FailPaymentsOfAsync(id, ct);
        factory.Clock.Advance(TimeSpan.FromMinutes(90));

        using var response = await SessionApi.CloseAsync(world.Driver, id, world.Driver.PaymentMethodId, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.InternalServerError, "server-error", ct);
        Assert.Equal("Open||", await SessionStateAsync(id, ct));
        Assert.Equal(versionBefore, await XminAsync(id, ct));
        Assert.Equal(0, await SessionApi.PaymentsAsync(postgres, id, ct));
        Assert.Equal(["opened:ParkingSession:true"], await OperatorApi.AuditActionsAsync(postgres, id, ct));
        Assert.Equal(factory.Published("sessions.opened"), await SessionApi.OutboxTypesAsync(postgres, id, ct));
        Assert.Equal(factory.RevenueWrittenByCommand(0), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
    }

    [Fact]
    public async Task CloseWithPayment_B2_AfterFailureIsCleared_Succeeds()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var id = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(1), ct);
        await postgres.FailPaymentsOfAsync(id, ct);
        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        (await SessionApi.CloseAsync(world.Driver, id, world.Driver.PaymentMethodId, ct)).Dispose();
        await postgres.StopFailingPaymentsOfAsync(id, ct);

        using var response = await SessionApi.CloseAsync(world.Driver, id, world.Driver.PaymentMethodId, ct);

        Assert.Equal("Paid", (await OperatorApi.OkAsync(response, ct)).GetProperty("status").GetString());
        Assert.Equal(1, await SessionApi.PaymentsAsync(postgres, id, ct));
        Assert.Equal(factory.Published("sessions.opened", "sessions.closed", "sessions.paid"), await SessionApi.OutboxTypesAsync(postgres, id, ct));
        Assert.Equal(factory.RevenueWrittenByCommand(1), await SessionApi.RevenuePaymentsAsync(postgres, world.SlotId, ct));
    }

    private async Task<string?> XminAsync(Guid id, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand("SELECT xmin::text FROM core.sessions WHERE id = $1");
        command.Parameters.AddWithValue(id);
        return await command.ExecuteScalarAsync(ct) as string;
    }

    private async Task<string?> SessionStateAsync(Guid id, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand(
            "SELECT status || '|' || coalesce(ended_at::text, '') || '|' || coalesce(amount::text, '') FROM core.sessions WHERE id = $1");
        command.Parameters.AddWithValue(id);
        return await command.ExecuteScalarAsync(ct) as string;
    }
}
