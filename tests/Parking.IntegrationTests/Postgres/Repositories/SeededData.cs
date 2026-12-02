using Parking.Domain.Parks;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Tariffs;
using Parking.Domain.Users;

namespace Parking.IntegrationTests.Postgres.Repositories;

/// <summary>A park in its own zone with one slot and tariff, and a driver with a vehicle and a payment method.</summary>
internal sealed record SeededData(
    Park Park,
    ParkingSlot Slot,
    Tariff Tariff,
    User User,
    Vehicle Vehicle,
    PaymentMethod PaymentMethod)
{
    public static readonly DateTimeOffset TariffStart = new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero);

    public ParkingSession OpenSession(DateTimeOffset startedAt) =>
        ParkingSession.Open(Slot.Id, Location, Vehicle.Id, User.Id, Tariff, startedAt, startedAt.AddHours(2)).Value;

    public SessionLocation Location => new(Park.Id, Park.ZoneId, Slot.VehicleType);
}
