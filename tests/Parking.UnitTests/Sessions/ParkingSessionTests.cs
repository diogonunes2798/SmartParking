using Parking.Domain.Common;
using Parking.Domain.Sessions;
using Parking.Domain.Tariffs;
using Parking.UnitTests.Tariffs;
using TestTariffs = Parking.UnitTests.Tariffs.Tariffs;

namespace Parking.UnitTests.Sessions;

/// <summary>Session rules of spec section 9: Open, then Closed, then Paid.</summary>
public sealed class ParkingSessionTests
{
    private static readonly DateTimeOffset Start = TestTariffs.ValidFrom.AddHours(9);

    private static readonly SessionLocation Location = new(Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Van);

    private readonly Tariff tariff = TestTariffs.Standard();

    [Fact]
    public void Open_ValidTariff_StartsOpenWithFixedTariff()
    {
        var slotId = Guid.CreateVersion7();
        var vehicleId = Guid.CreateVersion7();
        var userId = Guid.CreateVersion7();

        var result = ParkingSession.Open(slotId, Location, vehicleId, userId, tariff, Start, Start.AddHours(2));

        var session = result.Value;
        Assert.Equal(7, session.Id.Version);
        Assert.Equal(SessionStatus.Open, session.Status);
        Assert.Equal(slotId, session.SlotId);
        Assert.Equal(vehicleId, session.VehicleId);
        Assert.Equal(userId, session.UserId);
        Assert.Equal(tariff.Id, session.TariffId);
        Assert.Equal(Location.ParkId, session.ParkId);
        Assert.Equal(Location.ZoneId, session.ZoneId);
        Assert.Equal(VehicleType.Van, session.VehicleType);
        Assert.Equal(Start, session.StartedAt);
        Assert.Equal(Start.AddHours(2), session.PlannedEndAt);
        Assert.Null(session.EndedAt);
        Assert.Null(session.Amount);
    }

    [Fact]
    public void Open_TariffNotValidAtStart_FailsWithNoTariff()
    {
        var result = ParkingSession.Open(
            Guid.CreateVersion7(), Location, Guid.CreateVersion7(), Guid.CreateVersion7(),
            tariff, TestTariffs.ValidFrom.AddMinutes(-1), Start);

        Assert.Equal("sessions.no-tariff", result.Error?.Code);
    }

    [Fact]
    public void Open_PlannedEndNotAfterStart_FailsWithValidationFailed()
    {
        var result = ParkingSession.Open(
            Guid.CreateVersion7(), Location, Guid.CreateVersion7(), Guid.CreateVersion7(), tariff, Start, Start);

        Assert.Equal("validation-failed", result.Error?.Code);
    }

    [Fact]
    public void Extend_LaterPlannedEnd_UpdatesPlannedEnd()
    {
        var session = OpenSession();

        var result = session.Extend(Start.AddHours(3), now: Start.AddHours(1));

        Assert.True(result.IsSuccess);
        Assert.Equal(Start.AddHours(3), session.PlannedEndAt);
        Assert.Equal(SessionStatus.Open, session.Status);
    }

    [Fact]
    public void Extend_AfterPlannedEndHasPassed_AcceptsFutureEnd()
    {
        var session = OpenSession();

        var result = session.Extend(Start.AddHours(5), now: Start.AddHours(4));

        Assert.True(result.IsSuccess);
        Assert.Equal(Start.AddHours(5), session.PlannedEndAt);
    }

    [Theory]
    [InlineData(120, 60)]                // equal to the current planned end
    [InlineData(90, 60)]                 // earlier than the current planned end
    [InlineData(200, 240)]               // later than the planned end, but already past
    public void Extend_NotLaterThanPlannedEndOrNow_FailsWithInvalidExtension(int newEndMinutes, int nowMinutes)
    {
        var session = OpenSession();

        var result = session.Extend(Start.AddMinutes(newEndMinutes), now: Start.AddMinutes(nowMinutes));

        Assert.Equal("sessions.invalid-extension", result.Error?.Code);
        Assert.Equal(Start.AddHours(2), session.PlannedEndAt);
    }

    [Fact]
    public void Extend_ClosedSession_FailsWithInvalidState()
    {
        var session = OpenSession();
        session.Close(Start.AddHours(1), tariff);

        var result = session.Extend(Start.AddHours(3), now: Start.AddHours(1));

        Assert.Equal("sessions.invalid-state", result.Error?.Code);
    }

    [Fact]
    public void Close_OpenSession_ClosesWithAmountFromFixedTariff()
    {
        var session = OpenSession();
        var endedAt = Start.AddHours(25);

        var result = session.Close(endedAt, tariff);

        Assert.True(result.IsSuccess);
        Assert.Equal(SessionStatus.Closed, session.Status);
        Assert.Equal(endedAt, session.EndedAt);
        Assert.Equal(17.00m, session.Amount);
    }

    [Fact]
    public void Close_TwiceInARow_SecondFailsWithInvalidState()
    {
        var session = OpenSession();
        session.Close(Start.AddHours(1), tariff);

        var result = session.Close(Start.AddHours(2), tariff);

        Assert.Equal("sessions.invalid-state", result.Error?.Code);
        Assert.Equal(Start.AddHours(1), session.EndedAt);
        Assert.Equal(2.00m, session.Amount);
    }

    [Fact]
    public void Close_TariffOtherThanFixedOne_Throws()
    {
        var session = OpenSession();
        var otherTariff = TestTariffs.Standard();

        Assert.Throws<ArgumentException>(() => session.Close(Start.AddHours(1), otherTariff));
    }

    [Fact]
    public void Close_EndBeforeStart_Throws()
    {
        var session = OpenSession();

        Assert.Throws<ArgumentOutOfRangeException>(() => session.Close(Start.AddTicks(-1), tariff));
    }

    [Fact]
    public void Pay_ClosedSession_BecomesPaidWithPaymentOfTheAmount()
    {
        var session = OpenSession();
        session.Close(Start.AddHours(1), tariff);
        var paymentMethodId = Guid.CreateVersion7();
        var paidAt = Start.AddHours(1).AddSeconds(5);

        var result = session.Pay(paymentMethodId, paidAt);

        var payment = result.Value;
        Assert.Equal(SessionStatus.Paid, session.Status);
        Assert.Equal(7, payment.Id.Version);
        Assert.Equal(session.Id, payment.SessionId);
        Assert.Equal(paymentMethodId, payment.PaymentMethodId);
        Assert.Equal(2.00m, payment.Amount);
        Assert.Equal(paidAt, payment.PaidAt);
    }

    [Fact]
    public void Pay_OpenSession_FailsWithInvalidState()
    {
        var session = OpenSession();

        var result = session.Pay(Guid.CreateVersion7(), Start.AddHours(1));

        Assert.Equal("sessions.invalid-state", result.Error?.Code);
        Assert.Equal(SessionStatus.Open, session.Status);
    }

    [Fact]
    public void Pay_PaidSession_FailsWithInvalidState()
    {
        var session = OpenSession();
        session.Close(Start.AddHours(1), tariff);
        session.Pay(Guid.CreateVersion7(), Start.AddHours(1));

        var result = session.Pay(Guid.CreateVersion7(), Start.AddHours(2));

        Assert.Equal("sessions.invalid-state", result.Error?.Code);
    }

    private ParkingSession OpenSession() =>
        ParkingSession.Open(
            Guid.CreateVersion7(), Location, Guid.CreateVersion7(), Guid.CreateVersion7(),
            tariff, Start, Start.AddHours(2)).Value;
}
