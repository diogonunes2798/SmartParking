using Parking.Domain.Parks;

namespace Parking.UnitTests.Parks;

public sealed class ParkTests
{
    private static readonly GeoLocation Lisbon = new(38.7223, -9.1393);

    [Fact]
    public void Create_ValidAttributes_StartsAtVersionOne()
    {
        var operatorId = Guid.CreateVersion7();
        var zoneId = Guid.CreateVersion7();

        var park = Park.Create("Baixa", Lisbon, 120, ParkType.Garage, operatorId, zoneId);

        Assert.Equal(7, park.Id.Version);
        Assert.Equal("Baixa", park.Name);
        Assert.Equal(Lisbon, park.Location);
        Assert.Equal(120, park.Capacity);
        Assert.Equal(ParkType.Garage, park.Type);
        Assert.Equal(operatorId, park.OperatorId);
        Assert.Equal(zoneId, park.ZoneId);
        Assert.Equal(1, park.Version);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Create_CapacityNotPositive_Throws(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Park.Create("Baixa", Lisbon, capacity, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7()));
    }

    [Fact]
    public void Create_BlankName_Throws()
    {
        Assert.Throws<ArgumentException>(
            () => Park.Create(" ", Lisbon, 10, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7()));
    }

    [Fact]
    public void Update_NewAttributes_IncrementsVersion()
    {
        var park = Park.Create("Baixa", Lisbon, 120, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7());
        var zoneId = Guid.CreateVersion7();

        park.Update("Baixa Norte", Lisbon, 150, ParkType.Surface, park.OperatorId, zoneId);

        Assert.Equal("Baixa Norte", park.Name);
        Assert.Equal(150, park.Capacity);
        Assert.Equal(ParkType.Surface, park.Type);
        Assert.Equal(zoneId, park.ZoneId);
        Assert.Equal(2, park.Version);
    }

    [Fact]
    public void Update_CapacityNotPositive_ThrowsAndKeepsVersion()
    {
        var park = Park.Create("Baixa", Lisbon, 120, ParkType.Garage, Guid.CreateVersion7(), Guid.CreateVersion7());

        Assert.Throws<ArgumentOutOfRangeException>(
            () => park.Update("Baixa", Lisbon, 0, ParkType.Garage, park.OperatorId, park.ZoneId));
        Assert.Equal(120, park.Capacity);
        Assert.Equal(1, park.Version);
    }

    [Theory]
    [InlineData(90.0001, 0)]
    [InlineData(-90.0001, 0)]
    [InlineData(0, 180.0001)]
    [InlineData(0, -180.0001)]
    [InlineData(double.NaN, 0)]
    public void GeoLocation_OutOfRange_Throws(double latitude, double longitude)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GeoLocation(latitude, longitude));
    }
}
