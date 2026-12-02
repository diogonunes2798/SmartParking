using Parking.Application.Common;
using Parking.Application.Parks;
using Parking.Application.Slots;
using Parking.Application.Tariffs;
using Parking.Application.Users;
using Parking.Domain.Common;
using Parking.Domain.Sessions;
using Parking.Domain.Slots;
using Parking.Domain.Users;

namespace Parking.Application.Sessions;

/// <summary>
/// Opens a session with the tariff of the slot's zone valid now, fixed for the whole session
/// (B4). Opening does not change availability: that comes from sensor events only (spec section 9).
/// </summary>
public sealed class OpenSession(
    ISlotRepository slots,
    IParkRepository parks,
    ITariffRepository tariffs,
    IUserDirectory users,
    ISessionRepository sessions,
    AuditedCommit commit,
    TimeProvider clock)
{
    public async Task<Result<ParkingSession>> HandleAsync(
        Guid slotId, Guid vehicleId, DateTimeOffset plannedEndAt, Guid userId, CancellationToken cancellationToken)
    {
        if (await slots.GetAsync(slotId, cancellationToken) is not { } slot)
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(ParkingSlot), slotId));
        }

        // A deactivated slot takes no new sessions; one already open stays valid (F2-B4).
        if (!slot.IsActive)
        {
            return Result.Failure<ParkingSession>(SessionErrors.SlotInactive());
        }

        // Another driver's vehicle is reported as missing, so ids cannot be probed.
        if (await users.GetVehicleAsync(vehicleId, cancellationToken) is not { } vehicle || vehicle.UserId != userId)
        {
            return Result.Failure<ParkingSession>(ApplicationErrors.NotFound(nameof(Vehicle), vehicleId));
        }

        var now = clock.GetUtcNow();
        var park = await parks.GetAsync(slot.ParkId, cancellationToken)
            ?? throw new InvalidOperationException($"Slot {slot.Id} references missing park {slot.ParkId}.");
        if (await tariffs.FindValidAtAsync(park.ZoneId, now, cancellationToken) is not { } tariff)
        {
            return Result.Failure<ParkingSession>(SessionErrors.NoTariff());
        }

        var location = new SessionLocation(park.Id, park.ZoneId, slot.VehicleType);
        var opened = ParkingSession.Open(slot.Id, location, vehicle.Id, userId, tariff, now, plannedEndAt);
        if (!opened.IsSuccess)
        {
            return opened;
        }

        var session = opened.Value;
        sessions.Add(session);

        return await commit.CommitAsync(
            session, "opened", nameof(ParkingSession), session.Id, userId, [SessionOpened.From(session, now)], cancellationToken);
    }
}
