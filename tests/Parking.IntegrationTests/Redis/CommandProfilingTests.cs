using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Availability;
using Parking.Application.Diagnostics;
using Parking.Infrastructure.Redis;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Redis;

/// <summary>
/// F5-E3-PROFILE: the stages of each Redis command, recorded only when profiling is asked for. A
/// container of its own, because one test pauses it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CommandProfilingTests(PausableRedisFixture redis) : IClassFixture<PausableRedisFixture>
{
    private const string Phase = "parking.redis.command.phase";
    private const string Slow = "parking.redis.command.slow";

    private static readonly AvailabilityQuery Query = new(AvailabilityScope.Park, Guid.Parse("0193a1f0-0000-7000-8000-000000000001"), null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Drain_ProfilingAsked_RecordsEveryStageOfEachCommand()
    {
        await using var services = Services(profile: true);
        using var recorded = Listen(services, out var measurements);
        var readModel = services.GetRequiredService<IAvailabilityReadModel>();

        await readModel.GetAsync(Query, Ct);
        services.GetRequiredService<RedisCommandProfiler>().Drain();

        var stages = measurements.Where(m => m.Instrument == Phase && m.Command == "HGETALL").Select(m => m.Phase).Order().ToArray();
        Assert.Equal(["created_to_enqueued", "elapsed", "enqueued_to_sending", "response_to_completion", "sent_to_response"], stages);
        Assert.Contains(measurements, m => m.Command == "EXISTS");
        Assert.DoesNotContain(measurements, m => m.Instrument == Slow);
    }

    /// <summary>The API reads availability on a connection of its own (F5-E3-READS): its commands are profiled too.</summary>
    [Fact]
    public async Task Drain_ReadsOnTheirOwnConnection_RecordsTheirCommands()
    {
        await using var services = Services(profile: true, separateReads: true);
        using var recorded = Listen(services, out var measurements);

        await services.GetRequiredService<IAvailabilityReadModel>().GetAsync(Query, Ct);
        services.GetRequiredService<RedisCommandProfiler>().Drain();

        Assert.Contains(measurements, m => m.Instrument == Phase && m.Command == "HGETALL");
    }

    [Fact]
    public async Task Drain_CommandSlowerThan250Ms_CountsTheStageThatHeldTheMostTime()
    {
        await using var services = Services(profile: true);
        using var recorded = Listen(services, out var measurements);
        var readModel = services.GetRequiredService<IAvailabilityReadModel>();
        await readModel.GetAsync(Query, Ct);
        var profiler = services.GetRequiredService<RedisCommandProfiler>();
        profiler.Drain();

        await redis.PauseAsync(Ct);
        var held = readModel.GetAsync(Query, Ct);
        await Task.Delay(TimeSpan.FromMilliseconds(600), Ct);
        await redis.UnpauseAsync(Ct);
        await held;
        profiler.Drain();

        var slow = Assert.Single(measurements, m => m.Instrument == Slow && m.Command == "HGETALL");
        Assert.Equal("sent_to_response", slow.Phase);
    }

    [Fact]
    public async Task GetAsync_ProfilingNotAsked_RecordsNothingAndHasNoProfiler()
    {
        await using var services = Services(profile: false);
        using var recorded = Listen(services, out var measurements);

        await services.GetRequiredService<IAvailabilityReadModel>().GetAsync(Query, Ct);

        Assert.Null(services.GetService<RedisCommandProfiler>());
        Assert.Empty(measurements);
    }

    private ServiceProvider Services(bool profile, bool separateReads = false)
    {
        var services = new ServiceCollection().AddLogging().AddMetrics().AddSingleton(TimeProvider.System);
        services.AddRedisInfrastructure(redis.ConnectionString, "ready", TimeSpan.FromSeconds(5), separateReads: separateReads);
        if (profile)
        {
            services.AddRedisCommandProfiling();
        }

        return services.BuildServiceProvider();
    }

    private static MeterListener Listen(ServiceProvider services, out ConcurrentQueue<(string Instrument, string Command, string Phase)> measurements)
    {
        var scope = services.GetRequiredService<IMeterFactory>();
        var recorded = new ConcurrentQueue<(string, string, string)>();
        measurements = recorded;
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (instrument.Meter.Name == TelemetryNames.Meter && instrument.Meter.Scope == scope && instrument.Name.StartsWith("parking.redis.", StringComparison.Ordinal))
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<double>((instrument, _, tags, _) => recorded.Enqueue(Read(instrument, tags)));
        listener.SetMeasurementEventCallback<long>((instrument, _, tags, _) => recorded.Enqueue(Read(instrument, tags)));
        listener.Start();
        return listener;
    }

    private static (string, string, string) Read(Instrument instrument, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var command = string.Empty;
        var phase = string.Empty;
        foreach (var tag in tags)
        {
            if (tag.Key == "command")
            {
                command = (string)tag.Value!;
            }
            else if (tag.Key == "phase")
            {
                phase = (string)tag.Value!;
            }
        }

        return (instrument.Name, command, phase);
    }
}
