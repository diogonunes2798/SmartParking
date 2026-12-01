using Parking.Domain.Tariffs;

namespace Parking.UnitTests.Tariffs;

public sealed class TariffTests
{
    private static readonly DateTimeOffset From = Tariffs.ValidFrom;

    [Fact]
    public void Create_ValidPrices_SetsAttributesAndVersion7Id()
    {
        var zoneId = Guid.CreateVersion7();

        var tariff = Tariff.Create(zoneId, From, From.AddDays(30), 2.00m, 1.00m, 15.00m);

        Assert.Equal(7, tariff.Id.Version);
        Assert.Equal(zoneId, tariff.ZoneId);
        Assert.Equal(From, tariff.ValidFrom);
        Assert.Equal(From.AddDays(30), tariff.ValidTo);
        Assert.Equal(2.00m, tariff.PricePerHour);
        Assert.Equal(1.00m, tariff.MinimumPerPeriod);
        Assert.Equal(15.00m, tariff.MaximumPerPeriod);
        Assert.Equal(1, tariff.Version);
    }

    [Theory]
    [InlineData("-0.01", "0", "1")]      // negative price
    [InlineData("1", "-0.01", "1")]      // negative minimum
    [InlineData("1", "2", "1.99")]       // maximum below minimum
    public void Create_InvalidPrices_Throws(string price, string minimum, string maximum)
    {
        static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => Tariff.Create(Guid.CreateVersion7(), From, null, D(price), D(minimum), D(maximum)));
    }

    [Fact]
    public void Create_ValidToNotAfterValidFrom_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Tariff.Create(Guid.CreateVersion7(), From, From, 2.00m, 1.00m, 15.00m));
    }

    [Fact]
    public void Create_NonUtcInstant_Throws()
    {
        var lisbonSummer = new DateTimeOffset(2027, 6, 1, 0, 0, 0, TimeSpan.FromHours(1));

        Assert.Throws<ArgumentException>(
            () => Tariff.Create(Guid.CreateVersion7(), lisbonSummer, null, 2.00m, 1.00m, 15.00m));
    }

    [Theory]
    [InlineData(-1, false)]              // before validFrom
    [InlineData(0, true)]                // validFrom is inclusive
    [InlineData(29 * 24 * 60, true)]
    [InlineData(30 * 24 * 60, false)]    // validTo is exclusive
    public void IsValidAt_HalfOpenPeriod_IncludesStartExcludesEnd(int minutesFromStart, bool expected)
    {
        var tariff = Tariff.Create(Guid.CreateVersion7(), From, From.AddDays(30), 2.00m, 1.00m, 15.00m);

        Assert.Equal(expected, tariff.IsValidAt(From.AddMinutes(minutesFromStart)));
    }

    [Fact]
    public void IsValidAt_OpenEnded_ValidForever()
    {
        var tariff = Tariffs.Standard();

        Assert.True(tariff.IsValidAt(From.AddYears(50)));
    }

    [Fact]
    public void EndAt_OpenEnded_SetsValidToAndIncrementsVersion()
    {
        var tariff = Tariffs.Standard();

        var result = tariff.EndAt(From.AddDays(10));

        Assert.True(result.IsSuccess);
        Assert.Equal(From.AddDays(10), tariff.ValidTo);
        Assert.Equal(2, tariff.Version);
    }

    [Fact]
    public void EndAt_Earlier_ShortensValidity()
    {
        var tariff = Tariff.Create(Guid.CreateVersion7(), From, From.AddDays(30), 2.00m, 1.00m, 15.00m);

        var result = tariff.EndAt(From.AddDays(10));

        Assert.True(result.IsSuccess);
        Assert.Equal(From.AddDays(10), tariff.ValidTo);
    }

    [Fact]
    public void EndAt_Later_FailsWithInvalidValidity()
    {
        var tariff = Tariff.Create(Guid.CreateVersion7(), From, From.AddDays(30), 2.00m, 1.00m, 15.00m);

        var result = tariff.EndAt(From.AddDays(31));

        Assert.Equal("tariffs.invalid-validity", result.Error?.Code);
        Assert.Equal(From.AddDays(30), tariff.ValidTo);
        Assert.Equal(1, tariff.Version);
    }

    [Fact]
    public void EndAt_NotAfterValidFrom_FailsWithInvalidValidity()
    {
        var tariff = Tariffs.Standard();

        var result = tariff.EndAt(From);

        Assert.Equal("tariffs.invalid-validity", result.Error?.Code);
        Assert.Null(tariff.ValidTo);
    }
}
