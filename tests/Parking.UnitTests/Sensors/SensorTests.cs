using Parking.Domain.Sensors;

namespace Parking.UnitTests.Sensors;

public sealed class SensorTests
{
    [Fact]
    public void Create_ValidAttributes_StartsActiveAtVersionOne()
    {
        var slotId = Guid.CreateVersion7();

        var sensor = Sensor.Create(slotId, "magnetic-v1", "1.4.2");

        Assert.Equal(7, sensor.Id.Version);
        Assert.Equal(slotId, sensor.SlotId);
        Assert.Equal("magnetic-v1", sensor.Model);
        Assert.Equal("1.4.2", sensor.Firmware);
        Assert.Equal(SensorStatus.Active, sensor.Status);
        Assert.Equal(1, sensor.Version);
    }

    [Fact]
    public void Update_Deactivate_IncrementsVersion()
    {
        var sensor = Sensor.Create(Guid.CreateVersion7(), "magnetic-v1", "1.4.2");

        sensor.Update(sensor.SlotId, "magnetic-v1", "1.5.0", SensorStatus.Inactive);

        Assert.Equal("1.5.0", sensor.Firmware);
        Assert.Equal(SensorStatus.Inactive, sensor.Status);
        Assert.Equal(2, sensor.Version);
    }

    [Fact]
    public void Create_BlankModel_Throws()
    {
        Assert.Throws<ArgumentException>(() => Sensor.Create(Guid.CreateVersion7(), " ", "1.4.2"));
    }
}
