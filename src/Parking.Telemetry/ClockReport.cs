using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Parking.Application.Time;

namespace Parking.Telemetry;

/// <summary>
/// Logs the clock a host starts with, so a run's logs show whether every container had the same
/// simulated time (F5-7A).
/// </summary>
internal sealed partial class ClockReport(TimeProvider clock, ILogger<ClockReport> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var offset = clock is OffsetTimeProvider shifted ? shifted.Offset : TimeSpan.Zero;
        var now = clock.GetUtcNow();
        LogClock(logger, offset, now);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Clock offset {Offset}; application time {Now:O}")]
    private static partial void LogClock(ILogger logger, TimeSpan offset, DateTimeOffset now);
}
