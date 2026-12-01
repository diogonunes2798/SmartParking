using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Persistence;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Users;
using Parking.IntegrationTests.Api.Configuration;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary>
/// A park with one slot and a tariff of 2.00 EUR/h (minimum 1.00, maximum 15.00 per started 24 h)
/// created through the RF-06 endpoints, and a driver with a vehicle and a payment method seeded
/// through <see cref="IUserDirectory"/> (decision F2-USR). The driver's token carries the user id as <c>sub</c>.
/// </summary>
internal sealed record DriverWorld(
    Guid ParkId,
    Guid ZoneId,
    Guid SlotId,
    Guid TariffId,
    Driver Driver)
{
    public static readonly DateTimeOffset TariffStart = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    public static async Task<DriverWorld> CreateAsync(ApiFactory factory, PostgresFixture postgres, CancellationToken ct, bool withTariff = true)
    {
        using var operatorClient = OperatorApi.Client(factory);
        var zoneId = Guid.CreateVersion7();
        var parkId = await OperatorApi.CreateParkAsync(operatorClient, ct, zoneId);
        var slotId = await SlotAsync(operatorClient, parkId, ct);
        var tariffId = Guid.Empty;
        if (withTariff)
        {
            // Starts now: validity cannot start in the past (F2-TAR2), and sessions open now.
            using var tariff = await operatorClient.PostAsJsonAsync("/api/v1/tariffs", new
            {
                zoneId,
                validFrom = factory.Clock.GetUtcNow(),
                validTo = (DateTimeOffset?)null,
                pricePerHour = 2.00m,
                minimumPerPeriod = 1.00m,
                maximumPerPeriod = 15.00m,
            }, ct);
            tariffId = (await OperatorApi.CreatedAsync(tariff, ct)).GetProperty("id").GetGuid();
        }

        return new DriverWorld(parkId, zoneId, slotId, tariffId, await Driver.CreateAsync(factory, postgres, ct));
    }

    public async Task<Guid> AnotherSlotAsync(ApiFactory factory, CancellationToken ct)
    {
        using var operatorClient = OperatorApi.Client(factory);
        return await SlotAsync(operatorClient, ParkId, ct);
    }

    private static async Task<Guid> SlotAsync(HttpClient operatorClient, Guid parkId, CancellationToken ct)
    {
        using var slot = await operatorClient.PostAsJsonAsync("/api/v1/slots", new { parkId, code = $"S-{Guid.CreateVersion7():N}"[..20], vehicleType = "Car" }, ct);
        return (await OperatorApi.CreatedAsync(slot, ct)).GetProperty("id").GetGuid();
    }
}

/// <summary>A driver seeded with one vehicle and one payment method, and an HTTP client authenticated as them.</summary>
internal sealed record Driver(Guid UserId, Guid VehicleId, Guid PaymentMethodId, HttpClient Client)
{
    public static async Task<Driver> CreateAsync(ApiFactory factory, PostgresFixture postgres, CancellationToken ct)
    {
        var user = User.Create();
        var vehicle = Vehicle.Create(user.Id, VehicleType.Car);
        var paymentMethod = PaymentMethod.Create(user.Id, PaymentMethodType.Card, "tok_test_visa");
        await using (var scope = postgres.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<IUserDirectory>();
            users.AddUser(user);
            users.AddVehicle(vehicle);
            users.AddPaymentMethod(paymentMethod);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        }

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(["Driver"], subject: user.Id));
        return new Driver(user.Id, vehicle.Id, paymentMethod.Id, client);
    }
}

/// <summary>The factories' clocks only move forward; tests start from "now", never before the tariff.</summary>
internal static class SessionClock
{
    public static DateTimeOffset Start(ApiFactory factory)
    {
        var earliest = DriverWorld.TariffStart.AddHours(9);
        if (factory.Clock.GetUtcNow() < earliest)
        {
            factory.Clock.SetUtcNow(earliest);
        }

        // Whole seconds, so instants survive PostgreSQL's microsecond precision unchanged.
        var remainder = factory.Clock.GetUtcNow().Ticks % TimeSpan.TicksPerSecond;
        if (remainder != 0)
        {
            factory.Clock.Advance(TimeSpan.FromTicks(TimeSpan.TicksPerSecond - remainder));
        }

        return factory.Clock.GetUtcNow();
    }
}
