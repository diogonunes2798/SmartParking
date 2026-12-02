using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Parking.Simulator.Generation;

namespace Parking.Simulator.Sending;

/// <summary>
/// Registers one park with <see cref="HistoryOptions.Slots"/> slots and sends their
/// <see cref="HistoryPlan"/> to the API, a bounded number of requests at a time (F4-J1). The order
/// of arrival does not matter: the state follows <c>occurredAt</c>. Nothing is retried.
/// </summary>
internal sealed class HistorySeeder(HttpClient api, IssuerTokens tokens, TimeProvider clock)
{
    private const string SensorType = "magnetic-v1";

    /// <summary>Tokens last an hour and a large history may take longer.</summary>
    private static readonly TimeSpan TokenAge = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Lock gate = new();
    private string sensorToken = string.Empty;
    private DateTimeOffset tokenIssuedAt = DateTimeOffset.MinValue;

    public async Task<SeedResult> RunAsync(HistoryOptions options, int concurrency, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.Slots);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(concurrency);

        var started = clock.GetTimestamp();
        var catalog = new ApiCatalog(api, tokens.Create("ParkOperator"));
        var parkId = await catalog.CreateParkAsync("History", options.Slots, cancellationToken);
        var slots = new List<SimulatedSlot>(options.Slots);
        for (var i = 0; i < options.Slots; i++)
        {
            var sensor = await catalog.RegisterAsync(parkId, $"H-{i}", SensorType, cancellationToken);
            slots.Add(new SimulatedSlot(sensor.SlotId, sensor.SensorId));
        }

        var events = HistoryPlan.Create(slots, options);
        var accepted = 0;
        var duplicates = 0;
        var failed = 0;
        var failures = new ConcurrentQueue<string>();
        await Parallel.ForEachAsync(
            events,
            new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = cancellationToken },
            async (simulated, token) =>
            {
                var (status, failure) = await SendAsync(simulated, token);
                if (status == HttpStatusCode.Accepted)
                {
                    Interlocked.Increment(ref accepted);
                }
                else if (status == HttpStatusCode.OK)
                {
                    Interlocked.Increment(ref duplicates);
                }
                else if (Interlocked.Increment(ref failed) <= 20)
                {
                    failures.Enqueue(failure);
                }
            });

        return new SeedResult(
            slots.Count, events.Count, accepted, duplicates, failed, clock.GetElapsedTime(started).TotalSeconds, [.. failures]);
    }

    private async Task<(HttpStatusCode? Status, string Failure)> SendAsync(SimulatedEvent simulated, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/occupancy-events")
        {
            Content = JsonContent.Create(new
            {
                eventId = simulated.EventId,
                sensorId = simulated.SensorId,
                slotId = simulated.SlotId,
                type = simulated.Type,
                occurredAt = simulated.OccurredAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                sensorType = simulated.SensorType,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SensorToken());
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        try
        {
            using var response = await api.SendAsync(request, limit.Token);
            return (response.StatusCode, ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception exception) when ((exception is HttpRequestException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            return (null, "no answer: " + exception.GetType().Name);
        }
    }

    private string SensorToken()
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (now - tokenIssuedAt >= TokenAge)
            {
                (sensorToken, tokenIssuedAt) = (tokens.Create("Sensor"), now);
            }

            return sensorToken;
        }
    }
}
