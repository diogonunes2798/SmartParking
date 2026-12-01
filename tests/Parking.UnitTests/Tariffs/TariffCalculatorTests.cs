using Parking.Domain.Tariffs;

namespace Parking.UnitTests.Tariffs;

/// <summary>Decisions Q3 and F2-Q3: amount per started 24 h period, clamped, summed, rounded ToEven.</summary>
public sealed class TariffCalculatorTests
{
    private static readonly DateTimeOffset Start = Tariffs.ValidFrom.AddHours(9);

    [Theory]
    [InlineData(0, "1.00")]              // zero duration: the first period has started, so the minimum applies
    [InlineData(60, "1.00")]             // 1 min = 0.0333, below the minimum
    [InlineData(3540, "1.97")]           // 59 min = 1.9667
    [InlineData(3541, "2.00")]           // 59 min 1 s rounds up to 60 min
    [InlineData(27_000, "15.00")]        // 7 h 30 min = exactly the maximum
    [InlineData(28_800, "15.00")]        // 8 h = 16.00, clamped to the maximum
    [InlineData(86_400, "15.00")]        // exactly 24 h is one period
    [InlineData(86_460, "16.00")]        // 24 h 1 min: 15.00 + minimum 1.00
    [InlineData(90_000, "17.00")]        // 25 h: 15.00 + 2.00
    [InlineData(172_860, "31.00")]       // 48 h 1 min: 15.00 + 15.00 + 1.00
    public void Calculate_StandardTariff_ChargesPerStartedPeriod(int seconds, string expected)
    {
        var tariff = Tariffs.Standard();

        var amount = TariffCalculator.Calculate(tariff, Start, Start.AddSeconds(seconds));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), amount);
    }

    [Theory]
    [InlineData("0.10", "0.00")]         // 3 min = 0.005, midpoint rounds to the even 0.00
    [InlineData("0.50", "0.02")]         // 3 min = 0.025, midpoint rounds to the even 0.02
    [InlineData("0.30", "0.02")]         // 3 min = 0.015, midpoint rounds to the even 0.02
    public void Calculate_MidpointAmount_RoundsToEven(string pricePerHour, string expected)
    {
        var tariff = Tariffs.WithPrice(decimal.Parse(pricePerHour, System.Globalization.CultureInfo.InvariantCulture));

        var amount = TariffCalculator.Calculate(tariff, Start, Start.AddMinutes(3));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), amount);
    }

    [Fact]
    public void Calculate_EndBeforeStart_Throws()
    {
        var tariff = Tariffs.Standard();

        Assert.Throws<ArgumentOutOfRangeException>(() => TariffCalculator.Calculate(tariff, Start, Start.AddTicks(-1)));
    }
}
