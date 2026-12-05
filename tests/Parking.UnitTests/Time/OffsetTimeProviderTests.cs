using Parking.Application.Time;

namespace Parking.UnitTests.Time;

/// <summary>The simulated clock of the report (7.1.3; decision F5-H): the real time plus a fixed offset.</summary>
public sealed class OffsetTimeProviderTests
{
    [Theory]
    [InlineData("-100.00:00:00", -100 * 24 * 60)]
    [InlineData("02:30:00", 150)]
    [InlineData("00:00:00", 0)]
    public void FromSetting_WithOffset_ShiftsTheSystemTime(string setting, int minutes)
    {
        var clock = OffsetTimeProvider.FromSetting(setting);

        var before = DateTimeOffset.UtcNow;
        var now = clock.GetUtcNow();
        var after = DateTimeOffset.UtcNow;

        Assert.InRange(now, before.AddMinutes(minutes), after.AddMinutes(minutes));
        Assert.Equal(TimeSpan.FromMinutes(minutes), clock.Offset);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void FromSetting_WithoutValue_HasNoOffset(string? setting) =>
        Assert.Equal(TimeSpan.Zero, OffsetTimeProvider.FromSetting(setting).Offset);

    [Theory]
    [InlineData("yesterday")]
    [InlineData("100")] // TimeSpan would read it as 100 days
    [InlineData("-100 days")]
    public void FromSetting_WithUnreadableValue_Throws(string setting)
    {
        var failure = Assert.Throws<InvalidOperationException>(() => OffsetTimeProvider.FromSetting(setting));

        Assert.Contains("Clock:Offset", failure.Message, StringComparison.Ordinal);
    }
}
