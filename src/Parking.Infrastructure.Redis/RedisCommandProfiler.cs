using System.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Parking.Application.Diagnostics;
using StackExchange.Redis;
using StackExchange.Redis.Profiling;

namespace Parking.Infrastructure.Redis;

/// <summary>
/// Diagnosis only (F5-E3-PROFILE): where each Redis command spends its time, from StackExchange.Redis's
/// profiler. Registered only when asked for, because it costs an allocation per command; never in a
/// measured run. Every command is recorded, and for the slow ones the stage that held the most time is
/// counted. The library's times end when the command completes: the wait of the code that awaits it to
/// resume is not among them.
/// </summary>
internal sealed class RedisCommandProfiler : BackgroundService
{
    private const string CommandTag = "command";
    private const string PhaseTag = "phase";

    private static readonly TimeSpan SlowThreshold = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DrainInterval = TimeSpan.FromSeconds(1);

    // One session for the life of the host: a command still in flight at a drain is added to it when it
    // completes and read at the next one, so no slow command is lost.
    private readonly ProfilingSession session = new();
    private readonly TimeProvider clock;
    private readonly Histogram<double> phases;
    private readonly Counter<long> slow;

    public RedisCommandProfiler(IMeterFactory meterFactory, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        this.clock = clock;
        var meter = meterFactory.Create(TelemetryNames.Meter);
        phases = meter.CreateHistogram(
            "parking.redis.command.phase",
            unit: "s",
            description: "Time of a Redis command in each stage of the client, and in all of them (elapsed).",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2.5] });
        slow = meter.CreateCounter<long>("parking.redis.command.slow", description: "Commands of 250 ms or more, by the stage that held the most time.");
    }

    public void Attach(IConnectionMultiplexer connection) => connection.RegisterProfiler(() => session);

    public void Drain()
    {
        foreach (var command in session.FinishProfiling())
        {
            var name = new KeyValuePair<string, object?>(CommandTag, command.Command);
            (string Phase, TimeSpan Time)[] stages =
            [
                ("created_to_enqueued", command.CreationToEnqueued),
                ("enqueued_to_sending", command.EnqueuedToSending),
                ("sent_to_response", command.SentToResponse),
                ("response_to_completion", command.ResponseToCompletion),
            ];
            var longest = stages[0];
            foreach (var stage in stages)
            {
                phases.Record(stage.Time.TotalSeconds, name, new KeyValuePair<string, object?>(PhaseTag, stage.Phase));
                if (stage.Time > longest.Time)
                {
                    longest = stage;
                }
            }

            phases.Record(command.ElapsedTime.TotalSeconds, name, new KeyValuePair<string, object?>(PhaseTag, "elapsed"));
            if (command.ElapsedTime >= SlowThreshold)
            {
                slow.Add(1, name, new KeyValuePair<string, object?>(PhaseTag, longest.Phase));
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(DrainInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                Drain();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping: what is left is recorded below.
        }

        Drain();
    }
}
