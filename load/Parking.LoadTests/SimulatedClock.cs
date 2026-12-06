namespace Parking.LoadTests;

/// <summary>The clock of the stack under test: the real clock plus the offset the API runs with (F5-H-CLK).</summary>
internal sealed class SimulatedClock(TimeSpan offset, TimeProvider real)
{
    public DateTimeOffset Now => real.GetUtcNow() + offset;
}
