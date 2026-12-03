namespace Parking.Application.Time;

/// <summary>
/// The system clock moved by a fixed offset: the simulated clock of report section 7.1.3 (F5-7A),
/// used to run against a history whose dates are fixed. Only the time of day moves; timestamps,
/// elapsed time and timers stay on the system clock.
/// </summary>
public sealed class OffsetTimeProvider(TimeSpan offset) : TimeProvider
{
    public TimeSpan Offset { get; } = offset;

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Offset;
}
