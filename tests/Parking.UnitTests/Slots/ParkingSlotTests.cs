using Parking.Domain.Common;
using Parking.Domain.Slots;

namespace Parking.UnitTests.Slots;

public sealed class ParkingSlotTests
{
    [Fact]
    public void Create_ValidAttributes_StartsActiveAtVersionOne()
    {
        var parkId = Guid.CreateVersion7();

        var slot = ParkingSlot.Create(parkId, "A-012", VehicleType.Car);

        Assert.Equal(7, slot.Id.Version);
        Assert.Equal(parkId, slot.ParkId);
        Assert.Equal("A-012", slot.Code);
        Assert.Equal(VehicleType.Car, slot.VehicleType);
        Assert.True(slot.IsActive);
        Assert.Equal(1, slot.Version);
    }

    [Fact]
    public void Create_BlankCode_Throws()
    {
        Assert.Throws<ArgumentException>(() => ParkingSlot.Create(Guid.CreateVersion7(), "", VehicleType.Car));
    }

    [Fact]
    public void Update_MoveAndDeactivate_IncrementsVersion()
    {
        var slot = ParkingSlot.Create(Guid.CreateVersion7(), "A-012", VehicleType.Car);
        var otherPark = Guid.CreateVersion7();

        slot.Update(otherPark, "B-001", VehicleType.Van, isActive: false);

        Assert.Equal(otherPark, slot.ParkId);
        Assert.Equal("B-001", slot.Code);
        Assert.Equal(VehicleType.Van, slot.VehicleType);
        Assert.False(slot.IsActive);
        Assert.Equal(2, slot.Version);
    }
}
