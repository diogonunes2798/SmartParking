using Parking.Domain.Common;

namespace Parking.Domain.Slots;

/// <summary>
/// A parking slot. The code is unique per park (enforced by the database). A slot with an
/// open session may change or be deactivated; the session keeps its slot and tariff (F2-B4).
/// </summary>
public sealed class ParkingSlot
{
    private ParkingSlot()
    {
    }

    public Guid Id { get; private set; }

    public Guid ParkId { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public VehicleType VehicleType { get; private set; }

    public bool IsActive { get; private set; }

    public long Version { get; private set; }

    public static ParkingSlot Create(Guid parkId, string code, VehicleType vehicleType)
    {
        var slot = new ParkingSlot { Id = Guid.CreateVersion7() };
        slot.Apply(parkId, code, vehicleType, isActive: true);
        return slot;
    }

    public void Update(Guid parkId, string code, VehicleType vehicleType, bool isActive) =>
        Apply(parkId, code, vehicleType, isActive);

    private void Apply(Guid parkId, string code, VehicleType vehicleType, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        ParkId = parkId;
        Code = code;
        VehicleType = vehicleType;
        IsActive = isActive;
        Version++;
    }
}
