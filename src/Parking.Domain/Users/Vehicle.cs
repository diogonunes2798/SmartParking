using Parking.Domain.Common;

namespace Parking.Domain.Users;

/// <summary>
/// A user's vehicle (spec section 5). The plate is held only encrypted, with a keyed index to find
/// it by (Q16, F4-SEC); erasure removes both.
/// </summary>
public sealed class Vehicle
{
    private Vehicle()
    {
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public VehicleType Type { get; private set; }

    public string? EncryptedPlate { get; private set; }

    public string? PlateIndex { get; private set; }

    public static Vehicle Create(Guid userId, VehicleType type) =>
        new() { Id = Guid.CreateVersion7(), UserId = userId, Type = type };

    public static Vehicle Register(Guid userId, VehicleType type, string encryptedPlate, string plateIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedPlate);
        ArgumentException.ThrowIfNullOrWhiteSpace(plateIndex);

        return new Vehicle { Id = Guid.CreateVersion7(), UserId = userId, Type = type, EncryptedPlate = encryptedPlate, PlateIndex = plateIndex };
    }

    public void ErasePersonalData() => (EncryptedPlate, PlateIndex) = (null, null);
}
