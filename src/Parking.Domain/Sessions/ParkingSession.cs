using Parking.Domain.Common;
using Parking.Domain.Tariffs;

namespace Parking.Domain.Sessions;

/// <summary>
/// A parking session: Open, then Closed, then Paid (spec sections 5 and 9). The tariff is
/// fixed when the session opens (B4). Concurrency is the persistence layer's concern.
/// </summary>
public sealed class ParkingSession
{
    private ParkingSession()
    {
    }

    public Guid Id { get; private set; }

    public Guid SlotId { get; private set; }

    public Guid VehicleId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid TariffId { get; private set; }

    /// <summary>The slot's park when the session opened (F4-D4).</summary>
    public Guid ParkId { get; private set; }

    /// <summary>That park's zone when the session opened (F4-D4).</summary>
    public Guid ZoneId { get; private set; }

    /// <summary>The slot's vehicle type when the session opened, not the parked vehicle's (F4-D11).</summary>
    public VehicleType VehicleType { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset PlannedEndAt { get; private set; }

    public DateTimeOffset? EndedAt { get; private set; }

    public decimal? Amount { get; private set; }

    public SessionStatus Status { get; private set; }

    public static Result<ParkingSession> Open(
        Guid slotId,
        SessionLocation location,
        Guid vehicleId,
        Guid userId,
        Tariff tariff,
        DateTimeOffset startedAt,
        DateTimeOffset plannedEndAt)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(tariff);
        Instants.RequireUtc(startedAt, nameof(startedAt));
        Instants.RequireUtc(plannedEndAt, nameof(plannedEndAt));

        if (plannedEndAt <= startedAt)
        {
            return Result.Failure<ParkingSession>(SessionErrors.InvalidPlannedEnd());
        }

        if (!tariff.IsValidAt(startedAt))
        {
            return Result.Failure<ParkingSession>(SessionErrors.NoTariff());
        }

        return Result.Success(new ParkingSession
        {
            Id = Guid.CreateVersion7(),
            SlotId = slotId,
            VehicleId = vehicleId,
            UserId = userId,
            TariffId = tariff.Id,
            ParkId = location.ParkId,
            ZoneId = location.ZoneId,
            VehicleType = location.VehicleType,
            StartedAt = startedAt,
            PlannedEndAt = plannedEndAt,
            Status = SessionStatus.Open,
        });
    }

    /// <summary>
    /// Moves the indicative planned end later. It must be after both the current planned end
    /// and <paramref name="now"/>; the amount still uses the real duration (Q3).
    /// </summary>
    public Result Extend(DateTimeOffset plannedEndAt, DateTimeOffset now)
    {
        Instants.RequireUtc(plannedEndAt, nameof(plannedEndAt));

        if (Status != SessionStatus.Open)
        {
            return Result.Failure(SessionErrors.InvalidState(Status, "extended"));
        }

        if (plannedEndAt <= PlannedEndAt || plannedEndAt <= now)
        {
            return Result.Failure(SessionErrors.InvalidExtension(
                "The new planned end must be later than the current planned end and than now."));
        }

        PlannedEndAt = plannedEndAt;
        return Result.Success();
    }

    /// <summary>Closes the session and fixes its amount with the tariff fixed at opening.</summary>
    public Result Close(DateTimeOffset endedAt, Tariff tariff)
    {
        ArgumentNullException.ThrowIfNull(tariff);
        Instants.RequireUtc(endedAt, nameof(endedAt));

        if (tariff.Id != TariffId)
        {
            throw new ArgumentException($"The session's tariff is {TariffId}, not {tariff.Id}.", nameof(tariff));
        }

        if (Status != SessionStatus.Open)
        {
            return Result.Failure(SessionErrors.InvalidState(Status, "closed"));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(endedAt, StartedAt);

        Amount = TariffCalculator.Calculate(tariff, StartedAt, endedAt);
        EndedAt = endedAt;
        Status = SessionStatus.Closed;
        return Result.Success();
    }

    /// <summary>Records the simulated payment of a closed session's amount.</summary>
    public Result<Payment> Pay(Guid paymentMethodId, DateTimeOffset paidAt)
    {
        Instants.RequireUtc(paidAt, nameof(paidAt));

        if (Status != SessionStatus.Closed)
        {
            return Result.Failure<Payment>(SessionErrors.InvalidState(Status, "paid"));
        }

        var payment = Payment.Create(Id, paymentMethodId, Amount!.Value, paidAt);
        Status = SessionStatus.Paid;
        return Result.Success(payment);
    }
}
