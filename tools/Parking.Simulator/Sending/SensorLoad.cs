using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Parking.Simulator.Sending;

/// <summary>
/// Sends a fixed rate of events and probes the API while a new sensor type is introduced (I1;
/// F4-I1). Every probe tick sends one magnetic-v1 event, one multi-v2 event once the change is
/// done, and one availability query. A request fails when there is no answer within the timeout, on
/// a 5xx, or on any other status than the expected one (202 for an event, 200 for the query).
/// Requests start on schedule whether or not earlier ones have answered. Load and probe share this
/// process and host, which interferes with what they measure (to be addressed in F5).
/// </summary>
internal sealed class SensorLoad(HttpClient api, IssuerTokens tokens, TimeProvider clock)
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

    public async Task<SendResult> RunAsync(SendOptions options, CancellationToken cancellationToken)
    {
        var parkId = await CreateAsync("/api/v1/parks", new
        {
            name = "Load",
            latitude = 38.7107,
            longitude = -9.1366,
            capacity = options.OldSlots + options.NewSensors,
            type = "Garage",
            operatorId = Guid.CreateVersion7(),
            zoneId = Guid.CreateVersion7(),
        }, cancellationToken);
        var sensors = new List<LoadSensor>();
        for (var i = 0; i < options.OldSlots; i++)
        {
            sensors.Add(await RegisterAsync(parkId, $"OLD-{i}", OldType, cancellationToken));
        }

        // Warm-up, not measured: the first request of each route pays for its compilation.
        await SendAsync(Event(sensors[0]), HttpStatusCode.Accepted, options.Timeout * 10, cancellationToken);
        await SendAsync(Availability(parkId), HttpStatusCode.OK, options.Timeout * 10, cancellationToken);

        // Replaced as a whole when the change is done, so the schedules always read a complete list.
        LoadSensor[] active = [.. sensors];
        LoadSensor? probedNew = null;
        var started = clock.GetTimestamp();
        var change = Task.Run(
            async () =>
            {
                await Task.Delay(options.ChangeAfter, clock, cancellationToken);
                var at = clock.GetElapsedTime(started);
                var added = new List<LoadSensor>();
                for (var i = 0; i < options.NewSensors; i++)
                {
                    var sensor = await RegisterAsync(parkId, $"NEW-{i}", NewType, cancellationToken);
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
                if (await SendAsync(Event(sensor), HttpStatusCode.Accepted, options.Timeout, cancellationToken) is { } failure)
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
                    if (await SendAsync(check.Request, check.Expected, options.Timeout, cancellationToken) is { } failure)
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
            changed.Added.Count,
            failedTicks.Count * options.ProbeInterval.TotalSeconds,
            new ProbeSummary(
                options.ProbeInterval.TotalMilliseconds, probeStarts.Count, requests, failedRequests, failedTicks.Count, longest,
                gaps.Average(), gaps.Max()),
            new LoadSummary(sent, accepted, failed, newAccepted, loadStarts.Count / options.Duration.TotalSeconds),
            [.. failures.Take(20)],
            [.. changed.Added.Select(sensor => sensor.SlotId)]);
    }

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
            occurredAt = clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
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

    private async Task<LoadSensor> RegisterAsync(Guid parkId, string code, string type, CancellationToken cancellationToken)
    {
        var slotId = await CreateAsync("/api/v1/slots", new { parkId, code, vehicleType = "Car" }, cancellationToken);
        var sensorId = await CreateAsync("/api/v1/sensors", new { slotId, model = type, firmware = "1.0.0" }, cancellationToken);
        return new LoadSensor(slotId, sensorId, type);
    }

    private async Task<Guid> CreateAsync(string path, object body, CancellationToken cancellationToken)
    {
        using var request = Authorized(HttpMethod.Post, path, operatorToken);
        request.Content = JsonContent.Create(body);
        using var response = await api.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var created = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        return created.GetProperty("id").GetGuid();
    }

    private void Record(string failure) => failures.Enqueue(failure);
}
