using Microsoft.Extensions.Logging;
using Parking.Application.Time;

namespace Parking.Telemetry;

/// <summary>Records the clock offset at startup, so a run can be traced to the clock it used.</summary>
public static partial class ClockLog
{
    public static void ClockStarted(this ILogger logger, TimeProvider clock) =>
        LogOffset(logger, clock is OffsetTimeProvider offset ? offset.Offset : TimeSpan.Zero);

    [LoggerMessage(Level = LogLevel.Information, Message = "Clock offset: {ClockOffset}.")]
    private static partial void LogOffset(ILogger logger, TimeSpan clockOffset);
}
