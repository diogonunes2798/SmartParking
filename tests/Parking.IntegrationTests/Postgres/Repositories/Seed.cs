using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Repositories;

/// <summary>Seeds through the Application interfaces, as the simulator will (decision F2-USR).</summary>
internal static class Seed
{
    public static async Task<SeededData> BasicAsync(PostgresFixture fixture, CancellationToken ct)
    {
        var park = Park.Create("Baixa", new GeoLocation(38.7107, -9.1366), 100, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7());
        var slot = ParkingSlot.Create(park.Id, "A-001", VehicleType.Car);
        var tariff = Tariff.Create(park.ZoneId, SeededData.TariffStart, null, 2.00m, 1.00m, 15.00m);
        var user = User.Create();
        var vehicle = Vehicle.Create(user.Id, VehicleType.Car);
        var paymentMethod = PaymentMethod.Create(user.Id, PaymentMethodType.Card, "tok_test_visa");

        await using var scope = fixture.CreateScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<IParkRepository>().Add(park);
        services.GetRequiredService<ISlotRepository>().Add(slot);
        services.GetRequiredService<ITariffRepository>().Add(tariff);
        var users = services.GetRequiredService<IUserDirectory>();
        users.AddUser(user);
        users.AddVehicle(vehicle);
        users.AddPaymentMethod(paymentMethod);
        var result = await services.GetRequiredService<IUnitOfWork>().CommitAsync(ct);

        Assert.True(result.IsCommitted, $"Seeding failed with {result}.");
        return new SeededData(park, slot, tariff, user, vehicle, paymentMethod);
    }

    /// <summary>Another vehicle of a new driver, to open a second session elsewhere.</summary>
    public static async Task<Vehicle> VehicleAsync(PostgresFixture fixture, CancellationToken ct)
    {
        var user = User.Create();
        var vehicle = Vehicle.Create(user.Id, VehicleType.Car);

        await using var scope = fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserDirectory>();
        users.AddUser(user);
        users.AddVehicle(vehicle);
        Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        return vehicle;
    }

    public static async Task<CommitResult> InScopeAsync(PostgresFixture fixture, Action<IServiceProvider> register, CancellationToken ct)
    {
        await using var scope = fixture.CreateScope();
        register(scope.ServiceProvider);
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct);
    }
}
