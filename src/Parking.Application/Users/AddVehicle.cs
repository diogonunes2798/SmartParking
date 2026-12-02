using Parking.Application.Common;
using Parking.Domain.Common;
using Parking.Domain.Users;

namespace Parking.Application.Users;

/// <summary>Adds a vehicle with its plate, encrypted and indexed before the entity exists (F4-SEC).</summary>
public sealed class AddVehicle(
    IUserDirectory users, IPersonalDataProtector protector, IPlateIndex index, AuditedCommit change, TimeProvider clock)
{
    public async Task<Result<Vehicle>> HandleAsync(
        Guid userId, VehicleType type, string plate, Guid? actorId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plate);

        if (await users.GetUserForUpdateAsync(userId, cancellationToken) is null)
        {
            return Result.Failure<Vehicle>(ApplicationErrors.NotFound(nameof(User), userId));
        }

        var vehicle = Vehicle.Register(userId, type, protector.Protect(plate), index.Compute(PlateNumber.Normalise(plate)));
        users.AddVehicle(vehicle);

        var added = new VehicleAdded(Guid.CreateVersion7(), clock.GetUtcNow(), userId, vehicle.Id);
        return await change.CommitAsync(vehicle, "added", nameof(Vehicle), vehicle.Id, actorId, [added], cancellationToken);
    }
}
