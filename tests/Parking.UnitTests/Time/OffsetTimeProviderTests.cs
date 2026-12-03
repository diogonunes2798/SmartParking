using Parking.Application.Time;

namespace Parking.UnitTests.Time;

public sealed class OffsetTimeProviderTests
{
    [Fact]
    public void GetUtcNow_WithAnOffset_IsTheSystemTimeShifted()
    {
        var clock = ClockSetting.Create("-100.00:00:00");

        var before = DateTimeOffset.UtcNow.AddDays(-100);
        var now = clock.GetUtcNow();
        var after = DateTimeOffset.UtcNow.AddDays(-100);

        Assert.InRange(now, before, after);
        Assert.Equal(TimeSpan.Zero, now.Offset);
    }

    [Fact]
    public void Create_ANegativeOffsetAsARestoreWritesIt_IsAccepted()
    {
        // What a .NET TimeSpan prints, with days and seven fraction digits (scripts/restore.ps1).
        var offset = -new TimeSpan(12, 3, 4, 5, 678);

        var clock = Assert.IsType<OffsetTimeProvider>(ClockSetting.Create(offset.ToString()));

        Assert.InRange(clock.GetUtcNow() - DateTimeOffset.UtcNow, offset - TimeSpan.FromMinutes(1), offset + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task ElapsedTimeAndTimers_WithAnOffset_FollowTheSystemClock()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = ClockSetting.Create("-100.00:00:00");
        var started = clock.GetTimestamp();

        await Task.Delay(TimeSpan.FromMilliseconds(50), clock, ct);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20), clock);
        Assert.True(await timer.WaitForNextTickAsync(ct));

        Assert.InRange(clock.GetElapsedTime(started), TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("00:00:00")]
    public void Create_NoOffset_IsTheSystemClock(string? value)
    {
        Assert.Same(TimeProvider.System, ClockSetting.Create(value));
    }

    [Theory]
    [InlineData("yesterday")]
    [InlineData("-5")]
    [InlineData("00:00:00.0000001")]
    public void Create_AValueThatIsNotATimeSpanInWholeMilliseconds_Throws(string value)
    {
        // A wrong clock moves data silently, so the host must not start with one.
        Assert.Throws<InvalidOperationException>(() => ClockSetting.Create(value));
    }
}
