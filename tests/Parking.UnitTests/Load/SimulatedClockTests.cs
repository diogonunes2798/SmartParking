using Microsoft.Extensions.Time.Testing;
using Parking.LoadTests;

namespace Parking.UnitTests.Load;

public sealed class SimulatedClockTests
{
    [Fact]
    public void Now_NegativeOffset_IsBehindTheRealClock()
    {
        var real = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 17, 24, 50, TimeSpan.Zero));

        var clock = new SimulatedClock(-new TimeSpan(11, 24, 29), real);

        Assert.Equal(new DateTimeOffset(2026, 12, 6, 6, 0, 21, TimeSpan.Zero), clock.Now);
    }
}
