using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Persistence;
using Parking.Application.Sensors;
using Parking.Application.Sessions;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Domain.Common;
using Parking.Domain.Sensors;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Repositories;

/// <summary>
/// The unit of work turns expected conflicts into values: each named constraint into its
/// <see cref="ConstraintKeys"/> value and a lost xmin race into <see cref="CommitStatus.StaleVersion"/>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class UnitOfWorkTests(PostgresFixture fixture)
{
    private static readonly DateTimeOffset Start = SeededData.TariffStart.AddHours(9);

    [Fact]
    public async Task Commit_SecondOpenSessionOnSlot_ReturnsOpenSessionPerSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var otherVehicle = await Seed.VehicleAsync(fixture, ct);
        await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISessionRepository>().Add(data.OpenSession(Start)), ct);
        var second = ParkingSession.Open(data.Slot.Id, data.Location, otherVehicle.Id, otherVehicle.UserId, data.Tariff, Start, Start.AddHours(1)).Value;

        var result = await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISessionRepository>().Add(second), ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.OpenSessionPerSlot), result);
    }

    [Fact]
    public async Task Commit_SecondOpenSessionOfVehicle_ReturnsOpenSessionPerVehicle()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var otherPlace = await Seed.BasicAsync(fixture, ct);
        await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISessionRepository>().Add(data.OpenSession(Start)), ct);
        var second = ParkingSession.Open(otherPlace.Slot.Id, otherPlace.Location, data.Vehicle.Id, data.User.Id, otherPlace.Tariff, Start, Start.AddHours(1)).Value;

        var result = await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISessionRepository>().Add(second), ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.OpenSessionPerVehicle), result);
    }

    [Fact]
    public async Task Commit_DuplicateSlotCodeInPark_ReturnsSlotCodePerPark()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);

        var result = await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISlotRepository>()
            .Add(ParkingSlot.Create(data.Park.Id, data.Slot.Code, VehicleType.Car)), ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.SlotCodePerPark), result);
    }

    [Fact]
    public async Task Commit_SecondActiveSensorOnSlot_ReturnsActiveSensorPerSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISensorRepository>()
            .Add(Sensor.Create(data.Slot.Id, "magnetic-v1", "1.0.0")), ct);

        var result = await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISensorRepository>()
            .Add(Sensor.Create(data.Slot.Id, "multi-v2", "2.0.0")), ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.ActiveSensorPerSlot), result);
    }

    [Fact]
    public async Task Commit_OverlappingTariffInZone_ReturnsTariffPeriodPerZone()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var overlapping = Tariff.Create(data.Tariff.ZoneId, SeededData.TariffStart.AddDays(5), null, 3.00m, 1.00m, 20.00m);

        var result = await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ITariffRepository>().Add(overlapping), ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.TariffPeriodPerZone), result);
    }

    [Fact]
    public async Task Commit_SecondPaymentOfSession_ReturnsPaymentPerSession()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var session = data.OpenSession(Start);
        session.Close(Start.AddHours(1), data.Tariff);
        var firstPayment = session.Pay(data.PaymentMethod.Id, Start.AddHours(1)).Value;
        await Seed.InScopeAsync(fixture, s =>
        {
            var sessions = s.GetRequiredService<ISessionRepository>();
            sessions.Add(session);
            sessions.AddPayment(firstPayment);
        }, ct);

        // A second payment row only, without touching the session: the unique index is the barrier.
        var reread = await ReadClosedCopyAsync(session.Id, data.Tariff, ct);
        var result = await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISessionRepository>()
            .AddPayment(reread.Pay(data.PaymentMethod.Id, Start.AddHours(1)).Value), ct);

        Assert.Equal(CommitResult.UniqueViolation(ConstraintKeys.PaymentPerSession), result);
    }

    [Fact]
    public async Task Commit_ConcurrentChangeAlreadyCommitted_ReturnsStaleVersionAndKeepsWinner()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = await Seed.BasicAsync(fixture, ct);
        var session = data.OpenSession(Start);
        await Seed.InScopeAsync(fixture, s => s.GetRequiredService<ISessionRepository>().Add(session), ct);
        await using var first = fixture.CreateScope();
        await using var second = fixture.CreateScope();
        var firstCopy = await first.ServiceProvider.GetRequiredService<ISessionRepository>().GetForUpdateAsync(session.Id, ct);
        var secondCopy = await second.ServiceProvider.GetRequiredService<ISessionRepository>().GetForUpdateAsync(session.Id, ct);
        firstCopy!.Close(Start.AddHours(1), data.Tariff);
        secondCopy!.Close(Start.AddHours(3), data.Tariff);

        var firstResult = await first.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct);
        var secondResult = await second.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct);

        Assert.Equal(CommitResult.Committed, firstResult);
        Assert.Equal(CommitResult.StaleVersion, secondResult);
        await using var read = fixture.CreateScope();
        var stored = await read.ServiceProvider.GetRequiredService<ISessionRepository>().GetAsync(session.Id, ct);
        Assert.Equal(Start.AddHours(1), stored!.EndedAt);
    }

    private async Task<ParkingSession> ReadClosedCopyAsync(Guid id, Tariff tariff, CancellationToken ct)
    {
        await using var scope = fixture.CreateScope();
        var copy = await scope.ServiceProvider.GetRequiredService<ISessionRepository>().GetAsync(id, ct);
        Assert.Equal(SessionStatus.Paid, copy!.Status);
        // The domain refuses to pay twice; rebuild an equivalent closed session to forge a second payment.
        var forged = ParkingSession.Open(copy.SlotId, new SessionLocation(copy.ParkId, copy.ZoneId, copy.VehicleType), copy.VehicleId, copy.UserId, tariff, copy.StartedAt, copy.PlannedEndAt).Value;
        forged.Close(copy.EndedAt!.Value, tariff);
        typeof(ParkingSession).GetProperty(nameof(ParkingSession.Id))!.SetValue(forged, copy.Id);
        return forged;
    }
}
