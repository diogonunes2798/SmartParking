using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Parks;
using Parking.Application.Persistence;
using Parking.Application.Sensors;
using Parking.Application.Slots;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Parks;
using Parking.Domain.Sensors;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Repositories;

/// <summary>Parks, slots, sensors and the user directory: round trips and tracked updates.</summary>
[Trait("Category", "Integration")]
public sealed class ConfigurationRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Park_AddThenGet_RoundTripsLocationAndGeneratesGeography()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);

        await using var scope = fixture.CreateScope();
        var park = await scope.ServiceProvider.GetRequiredService<IParkRepository>().GetAsync(data.Park.Id, ct);

        Assert.NotNull(park);
        Assert.Equal(data.Park.Location, park.Location);
        Assert.Equal(ParkType.Garage, park.Type);
        Assert.Equal(data.Park.ZoneId, park.ZoneId);
        Assert.Equal(1, park.Version);
        await using var command = fixture.DataSource.CreateCommand("SELECT ST_AsText(location) FROM core.parks WHERE id = $1");
        command.Parameters.AddWithValue(data.Park.Id);
        Assert.Equal("POINT(-9.1366 38.7107)", await command.ExecuteScalarAsync(ct));
    }

    [Fact]
    public async Task Park_UpdateThenCommit_PersistsChangeAndVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);

        await using (var scope = fixture.CreateScope())
        {
            var park = await scope.ServiceProvider.GetRequiredService<IParkRepository>().GetForUpdateAsync(data.Park.Id, ct);
            park!.Update("Baixa Norte", new GeoLocation(38.72, -9.14), 150, ParkType.Surface, park.OperatorId, park.ZoneId);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        }

        await using var read = fixture.CreateScope();
        var stored = await read.ServiceProvider.GetRequiredService<IParkRepository>().GetAsync(data.Park.Id, ct);
        Assert.Equal("Baixa Norte", stored!.Name);
        Assert.Equal(150, stored.Capacity);
        Assert.Equal(new GeoLocation(38.72, -9.14), stored.Location);
        Assert.Equal(2, stored.Version);
    }

    [Fact]
    public async Task Slot_UpdateThenCommit_PersistsMoveAndDeactivation()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var other = await Seed.BasicAsync(fixture, ct);

        await using (var scope = fixture.CreateScope())
        {
            var slot = await scope.ServiceProvider.GetRequiredService<ISlotRepository>().GetForUpdateAsync(data.Slot.Id, ct);
            slot!.Update(other.Park.Id, "B-007", VehicleType.Van, isActive: false);
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
        }

        await using var read = fixture.CreateScope();
        var stored = await read.ServiceProvider.GetRequiredService<ISlotRepository>().GetAsync(data.Slot.Id, ct);
        Assert.Equal(other.Park.Id, stored!.ParkId);
        Assert.Equal("B-007", stored.Code);
        Assert.Equal(VehicleType.Van, stored.VehicleType);
        Assert.False(stored.IsActive);
        Assert.Equal(2, stored.Version);
    }

    [Fact]
    public async Task Sensor_AddThenGet_RoundTrips()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var sensor = Sensor.Create(data.Slot.Id, "magnetic-v1", "1.4.2");

        await Seed.InScopeAsync(fixture, services => services.GetRequiredService<ISensorRepository>().Add(sensor), ct);
        await using var scope = fixture.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<ISensorRepository>().GetAsync(sensor.Id, ct);

        Assert.Equal(data.Slot.Id, stored!.SlotId);
        Assert.Equal("magnetic-v1", stored.Model);
        Assert.Equal(SensorStatus.Active, stored.Status);
    }

    [Fact]
    public async Task UserDirectory_AddThenGet_ReturnsVehicleAndPaymentMethod()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);

        await using var scope = fixture.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserDirectory>();
        var vehicle = await users.GetVehicleAsync(data.Vehicle.Id, ct);
        var paymentMethod = await users.GetPaymentMethodAsync(data.PaymentMethod.Id, ct);

        Assert.Equal(data.User.Id, vehicle!.UserId);
        Assert.Equal(VehicleType.Car, vehicle.Type);
        Assert.Equal(data.User.Id, paymentMethod!.UserId);
        Assert.Equal("tok_test_visa", paymentMethod.Token);
    }
}
