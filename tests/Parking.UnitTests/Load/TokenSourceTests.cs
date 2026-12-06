using Microsoft.Extensions.Time.Testing;
using Parking.LoadTests;
using Parking.Simulator.Sending;

namespace Parking.UnitTests.Load;

public sealed class TokenSourceTests
{
    [Fact]
    public void Current_WithinHalfAnHour_IsTheSameToken()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero));
        var source = new TokenSource(new IssuerTokens("a-key-of-at-least-thirty-two-characters", clock), "Sensor", clock);
        var first = source.Current;

        clock.Advance(TimeSpan.FromMinutes(29));

        Assert.Equal(first, source.Current);
    }

    [Fact]
    public void Current_AfterHalfAnHour_IsANewTokenSoAnHourLongRunNeverExpires()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero));
        var source = new TokenSource(new IssuerTokens("a-key-of-at-least-thirty-two-characters", clock), "Sensor", clock);
        var first = source.Current;

        clock.Advance(TimeSpan.FromMinutes(31));

        Assert.NotEqual(first, source.Current);
    }
}
