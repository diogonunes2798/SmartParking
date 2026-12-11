using System.Net;
using System.Net.Http.Json;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary>
/// Scenario B4 (spec section 12): changing the tariff, the park or the slot while sessions are
/// open keeps integrity and the amount. The tariff is fixed when the session opens (spec
/// section 9); a slot may move, change type or be deactivated with an open session (F2-B4).
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "B4")]
public abstract class ChangesWithOpenSessionsScenarios(ApiFactory factory)
{
    private readonly ITestDatabase postgres = factory.Database;

    [Fact]
    public async Task NewTariffVersion_B4_OpenSessionKeepsItsTariff()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var open = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(2), ct);
        using var operatorClient = OperatorApi.Client(factory);

        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        var change = factory.Clock.GetUtcNow();
        using (var ended = await operatorClient.PutAsJsonAsync($"/api/v1/tariffs/{world.TariffId}", new { validTo = change }, ct))
        {
            Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        }

        Guid newTariff;
        using (var created = await operatorClient.PostAsJsonAsync("/api/v1/tariffs", new
        {
            zoneId = world.ZoneId,
            validFrom = change,
            validTo = (DateTimeOffset?)null,
            pricePerHour = 4.00m,
            minimumPerPeriod = 1.00m,
            maximumPerPeriod = 30.00m,
        }, ct))
        {
            newTariff = (await OperatorApi.CreatedAsync(created, ct)).GetProperty("id").GetGuid();
        }

        var later = await Driver.CreateAsync(factory, postgres, ct);
        var laterSlot = await world.AnotherSlotAsync(factory, ct);
        var laterSession = await SessionApi.OpenedAsync(later, laterSlot, change.AddHours(2), ct);
        factory.Clock.Advance(TimeSpan.FromMinutes(90));

        using var closedOld = await SessionApi.CloseAsync(world.Driver, open, null, ct);
        using var closedNew = await SessionApi.CloseAsync(later, laterSession, null, ct);

        var old = await OperatorApi.OkAsync(closedOld, ct);
        Assert.Equal(world.TariffId, old.GetProperty("tariffId").GetGuid());
        Assert.Equal(4.00m, old.GetProperty("amount").GetDecimal());        // 120 min at the fixed 2.00 EUR/h
        var renewed = await OperatorApi.OkAsync(closedNew, ct);
        Assert.Equal(newTariff, renewed.GetProperty("tariffId").GetGuid());
        Assert.Equal(6.00m, renewed.GetProperty("amount").GetDecimal());    // 90 min at the new 4.00 EUR/h
    }

    [Fact]
    public async Task SlotAndParkChanges_B4_KeepIntegrityAndAmount()
    {
        var ct = TestContext.Current.CancellationToken;
        var start = SessionClock.Start(factory);
        var world = await DriverWorld.CreateAsync(factory, postgres, ct);
        var open = await SessionApi.OpenedAsync(world.Driver, world.SlotId, start.AddHours(2), ct);
        using var operatorClient = OperatorApi.Client(factory);
        // The new zone has its own tariff, so a second session reaches the open-session index.
        var otherZone = Guid.CreateVersion7();
        var otherPark = await OperatorApi.CreateParkAsync(operatorClient, ct, otherZone);
        using (var tariff = await operatorClient.PostAsJsonAsync("/api/v1/tariffs", new
        {
            zoneId = otherZone,
            validFrom = factory.Clock.GetUtcNow(),
            validTo = (DateTimeOffset?)null,
            pricePerHour = 9.00m,
            minimumPerPeriod = 1.00m,
            maximumPerPeriod = 50.00m,
        }, ct))
        {
            Assert.Equal(HttpStatusCode.Created, tariff.StatusCode);
        }


        using (var slot = await operatorClient.PutAsJsonAsync(
            $"/api/v1/slots/{world.SlotId}", new { parkId = otherPark, code = "MOVED-1", vehicleType = "Van", isActive = true }, ct))
        {
            Assert.Equal(HttpStatusCode.OK, slot.StatusCode);
        }

        using (var park = await operatorClient.PutAsJsonAsync(
            $"/api/v1/parks/{world.ParkId}", OperatorApi.ParkBody(name: "Renamed", capacity: 10), ct))
        {
            Assert.Equal(HttpStatusCode.OK, park.StatusCode);
        }

        var other = await Driver.CreateAsync(factory, postgres, ct);
        using var occupied = await SessionApi.OpenAsync(other, world.SlotId, start.AddHours(2), ct);
        await ProblemAssertions.AssertProblemAsync(occupied, HttpStatusCode.Conflict, "sessions.slot-already-occupied", ct);

        // Deactivating it now keeps the open session; new sessions are refused (F2-SLOT).
        using (var deactivated = await operatorClient.PutAsJsonAsync(
            $"/api/v1/slots/{world.SlotId}", new { parkId = otherPark, code = "MOVED-1", vehicleType = "Van", isActive = false }, ct))
        {
            Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
        }

        using var inactive = await SessionApi.OpenAsync(other, world.SlotId, start.AddHours(2), ct);
        await ProblemAssertions.AssertProblemAsync(inactive, HttpStatusCode.Conflict, "sessions.slot-inactive", ct);

        factory.Clock.Advance(TimeSpan.FromMinutes(90));
        using var closed = await SessionApi.CloseAsync(world.Driver, open, world.Driver.PaymentMethodId, ct);

        var session = await OperatorApi.OkAsync(closed, ct);
        Assert.Equal("Paid", session.GetProperty("status").GetString());
        Assert.Equal(world.SlotId, session.GetProperty("slotId").GetGuid());
        Assert.Equal(world.TariffId, session.GetProperty("tariffId").GetGuid());
        Assert.Equal(3.00m, session.GetProperty("amount").GetDecimal());   // fixed 2.00 EUR/h, not the new zone's 9.00
        Assert.Equal(1, await SessionApi.PaymentsAsync(postgres, open, ct));

        // Revenue is attributed to the park, zone and slot type fixed at opening (F4-D4, F4-D11): in the
        // event published, or in the revenue written by the command where there is no bus.
        if (!factory.PublishesDomainEvents)
        {
            Assert.Equal($"{world.ParkId}|{world.ZoneId}|Car|3.00", await RevenueOfAsync(world.SlotId, ct));
            return;
        }

        var paid = await SessionApi.OutboxPayloadAsync(postgres, open, "sessions.paid", ct);
        Assert.Equal(world.ParkId, paid.GetProperty("parkId").GetGuid());
        Assert.Equal(world.ZoneId, paid.GetProperty("zoneId").GetGuid());
        Assert.Equal("Car", paid.GetProperty("vehicleType").GetString());
    }

    private async Task<string?> RevenueOfAsync(Guid slotId, CancellationToken ct)
    {
        await using var command = postgres.DataSource.CreateCommand(
            "SELECT park_id || '|' || zone_id || '|' || vehicle_type || '|' || amount FROM analytics.revenue_month WHERE slot_id = $1");
        command.Parameters.AddWithValue(slotId);
        return await command.ExecuteScalarAsync(ct) as string;
    }
}
