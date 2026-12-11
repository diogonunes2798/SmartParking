using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Parking.Simulator.Sending;

/// <summary>
/// Sends a fixed rate of events and probes the API while a new sensor type is introduced (I1;
/// F4-I1). Events are dated <paramref name="eventClockOffset"/> from the clock, the simulated clock of a restored
/// stack (F5-H); tokens and timings stay on the real one. Every probe tick sends one magnetic-v1 event, one multi-v2 event once the change is
/// done, and one availability query. With no new sensor (J1) there is no change. A request fails when there is no answer within the timeout, on
/// a 5xx, or on any other status than the expected one (202 for an event, 200 for the query).
/// Requests start on schedule whether or not earlier ones have answered. Load and probe share this
/// process and host, which interferes with what they measure (to be addressed in F5).
/// </summary>
internal sealed class SensorLoad(HttpClient api, IssuerTokens tokens, TimeProvider clock, TimeSpan eventClockOffset = default)
{
    private const string OldType = "magnetic-v1";
    private const string NewType = "multi-v2";

    private readonly ConcurrentQueue<string> failures = new();
    private readonly string sensorToken = tokens.Create("Sensor");
    private readonly string driverToken = tokens.Create("Driver");
    private readonly string operatorToken = tokens.Create("ParkOperator");

    private int sequence;
    private int accepted;
    private int failed;
    private int newAccepted;
    private long firstNewAcceptedTicks = -1;
    private readonly ConcurrentBag<(TimeSpan Start, double Milliseconds)> oldLatencies = [];

    public async Task<SendResult> RunAsync(SendOptions options, CancellationToken cancellationToken)
    {
        var catalog = new ApiCatalog(api, operatorToken);
        var parkId = await catalog.CreateParkAsync("Load", options.OldSlots + options.NewSensors, cancellationToken);
        var sensors = new List<LoadSensor>();
        for (var i = 0; i < options.OldSlots; i++)
        {
            sensors.Add(await catalog.RegisterAsync(parkId, $"OLD-{i}", OldType, cancellationToken));
        }

        // Warm-up, not measured: the first request of each route pays for its compilation.
        await SendAsync(Event(sensors[0]), HttpStatusCode.Accepted, options.Timeout * 10, cancellationToken);
        await SendAsync(Availability(parkId), HttpStatusCode.OK, options.Timeout * 10, cancellationToken);

        // Replaced as a whole when the change is done, so the schedules always read a complete list.
        LoadSensor[] active = [.. sensors];
        LoadSensor? probedNew = null;
        var started = clock.GetTimestamp();
        // With no new sensor there is no change to wait for (F4-J1).
        var change = options.NewSensors == 0
            ? Task.FromResult((At: TimeSpan.Zero, Took: TimeSpan.Zero, Added: new List<LoadSensor>()))
            : Task.Run(
            async () =>
            {
                await Task.Delay(options.ChangeAfter, clock, cancellationToken);
                var at = clock.GetElapsedTime(started);
                var added = new List<LoadSensor>();
                for (var i = 0; i < options.NewSensors; i++)
                {
                    var sensor = await catalog.RegisterAsync(parkId, $"NEW-{i}", NewType, cancellationToken);
                    added.Add(sensor);
                    // From the moment it exists: the API must know it for its first event.
                    Volatile.Write(ref active, [.. active, sensor]);
                    Volatile.Write(ref probedNew, added[0]);
                }

                return (At: at, Took: clock.GetElapsedTime(started) - at, Added: added);
            },
            cancellationToken);

        var sent = 0;
        var load = ScheduleAsync(
            TimeSpan.FromSeconds(1 / options.EventsPerSecond), options.Duration, started,
            async tick =>
            {
                var current = Volatile.Read(ref active);
                var sensor = current[tick % current.Length];
                Interlocked.Increment(ref sent);
                var begun = clock.GetElapsedTime(started);
                var failure = await SendAsync(Event(sensor), HttpStatusCode.Accepted, options.Timeout, cancellationToken);
                if (sensor.Type == OldType)
                {
                    oldLatencies.Add((begun, (clock.GetElapsedTime(started) - begun).TotalMilliseconds));
                }

                if (failure is not null)
                {
                    Interlocked.Increment(ref failed);
                    Record($"load {sensor.Type}: {failure}");
                }
                else
                {
                    Interlocked.Increment(ref accepted);
                    if (sensor.Type == NewType)
                    {
                        Interlocked.Increment(ref newAccepted);
                        NoteFirstNewAccepted(started);
                    }
                }
            },
            cancellationToken);

        var requests = 0;
        var failedRequests = 0;
        var failedTicks = new ConcurrentDictionary<int, bool>();
        var probe = ScheduleAsync(
            options.ProbeInterval, options.Duration, started,
            async tick =>
            {
                var checks = new List<(string Name, HttpRequestMessage Request, HttpStatusCode Expected)>
                {
                    ("event " + OldType, Event(sensors[0]), HttpStatusCode.Accepted),
                    ("availability", Availability(parkId), HttpStatusCode.OK),
                };
                if (Volatile.Read(ref probedNew) is { } added)
                {
                    checks.Add(("event " + NewType, Event(added), HttpStatusCode.Accepted));
                }

                await Task.WhenAll(checks.Select(async check =>
                {
                    Interlocked.Increment(ref requests);
                    var probeFailure = await SendAsync(check.Request, check.Expected, options.Timeout, cancellationToken);
                    if (probeFailure is null && check.Name == "event " + NewType)
                    {
                        NoteFirstNewAccepted(started);
                    }

                    if (probeFailure is { } failure)
                    {
                        Interlocked.Increment(ref failedRequests);
                        failedTicks[tick] = true;
                        Record($"probe {check.Name} at tick {tick}: {failure}");
                    }
                }));
            },
            cancellationToken);

        var loadStarts = await load;
        var probeStarts = await probe;
        var changed = await change;

        var gaps = probeStarts.Zip(probeStarts.Skip(1), (a, b) => (b - a).TotalMilliseconds).DefaultIfEmpty(0).ToList();
        var longest = 0;
        var run = 0;
        for (var tick = 0; tick < probeStarts.Count; tick++)
        {
            run = failedTicks.ContainsKey(tick) ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return new SendResult(
            options.Duration.TotalSeconds,
            changed.At.TotalSeconds,
            changed.Took.TotalSeconds,
            firstNewAcceptedTicks < 0 ? null : (new TimeSpan(Interlocked.Read(ref firstNewAcceptedTicks)) - changed.At).TotalSeconds,
            changed.Added.Count,
            failedTicks.Count * options.ProbeInterval.TotalSeconds,
            new ProbeSummary(
                options.ProbeInterval.TotalMilliseconds, probeStarts.Count, requests, failedRequests, failedTicks.Count, longest,
                gaps.Average(), gaps.Max()),
            new LoadSummary(sent, accepted, failed, newAccepted, loadStarts.Count / options.Duration.TotalSeconds),
            LatencySummary.Of(oldLatencies, options.NewSensors == 0 ? TimeSpan.MaxValue : changed.At),
            [.. failures.Take(20)],
            [.. changed.Added.Select(sensor => sensor.SlotId)]);
    }

    /// <summary>The first 202 for a new-type event, whichever of the load and the probe sent it: the end of the change (I3).</summary>
    private void NoteFirstNewAccepted(long started) =>
        Interlocked.CompareExchange(ref firstNewAcceptedTicks, clock.GetElapsedTime(started).Ticks, -1);

    /// <summary>Starts <paramref name="work"/> every period on an absolute schedule; returns when each started.</summary>
    private async Task<List<TimeSpan>> ScheduleAsync(
        TimeSpan period, TimeSpan duration, long started, Func<int, Task> work, CancellationToken cancellationToken)
    {
        var starts = new List<TimeSpan>();
        var running = new List<Task>();
        // A whole number of ticks: 17 per second for 10 s is 170, whatever the period rounds to.
        var ticks = (int)Math.Round(duration / period);
        for (var tick = 0; tick < ticks; tick++)
        {
            var wait = (tick * period) - clock.GetElapsedTime(started);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, clock, cancellationToken);
            }

            starts.Add(clock.GetElapsedTime(started));
            running.Add(work(tick));
        }

        await Task.WhenAll(running);
        return starts;
    }

    /// <summary>Null when the answer is the expected one; otherwise what happened.</summary>
    private async Task<string?> SendAsync(HttpRequestMessage request, HttpStatusCode expected, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var owned = request;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            using var response = await api.SendAsync(owned, limit.Token);
            return response.StatusCode == expected ? null : ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when ((exception is HttpRequestException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            return "no answer: " + exception.GetType().Name;
        }
    }

    private HttpRequestMessage Event(LoadSensor sensor)
    {
        var count = Interlocked.Increment(ref sequence);
        object metadata = sensor.Type == NewType
            ? new { co2Ppm = 400 + (count % 200), airQuality = new { pm25 = 7.5, window = new[] { 1, 5, 15 } } }
            : new { temperatureC = 18.2 };
        var request = Authorized(HttpMethod.Post, "/api/v1/occupancy-events", sensorToken);
        request.Content = JsonContent.Create(new
        {
            eventId = Guid.CreateVersion7(),
            sensorId = sensor.SensorId,
            slotId = sensor.SlotId,
            type = count % 2 == 0 ? "occupied" : "free",
            occurredAt = (clock.GetUtcNow() + eventClockOffset).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            sensorType = sensor.Type,
            metadata,
        });
        return request;
    }

    private HttpRequestMessage Availability(Guid parkId) => Authorized(HttpMethod.Get, $"/api/v1/availability?parkId={parkId}", driverToken);

    private static HttpRequestMessage Authorized(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private void Record(string failure) => failures.Enqueue(failure);
}
