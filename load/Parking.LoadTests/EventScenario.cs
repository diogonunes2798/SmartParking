using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using NBomber.Contracts;
using NBomber.CSharp;

namespace Parking.LoadTests;

/// <summary>
/// The open-model scenario of E1 to E3: deliveries start at a fixed rate whether or not the earlier
/// ones have answered, each the next of the plan, and the status of every answer is compared with
/// what that kind of delivery is owed.
/// </summary>
internal sealed class EventScenario(
    ScenarioDefinition definition, RunPlan plan, IHttpClientFactory clients, TokenSource sensorToken, RunTally tally)
{
    public const string ClientName = "api";

    private long next = -1;

    public ScenarioProps Create()
    {
        var (rate, interval) = Inject(definition.EventsPerSecond, plan.DeliveriesPerEvent);
        var scenario = Scenario.Create(definition.Id, SendAsync);
        // The warm-up is a phase of its own in NBomber, before the measured duration, and its results are left out of the statistics.
        return (definition.WarmUp > TimeSpan.Zero ? scenario.WithWarmUpDuration(definition.WarmUp) : scenario.WithoutWarmUp())
            .WithLoadSimulations(Simulation.Inject(rate, interval, definition.Duration));
    }

    /// <summary>
    /// The whole-number rate over a whole number of seconds (at most 10) that makes the given rate: 8.5/s is 17 every 2 s. A rate
    /// with none is one request every 1 / rate seconds. With <paramref name="deliveriesPerEvent"/> above 1, the interval shrinks
    /// by as much, so that the extra deliveries go on top of the rate.
    /// </summary>
    internal static (int Rate, TimeSpan Interval) Inject(decimal eventsPerSecond, double deliveriesPerEvent = 1)
    {
        var (count, interval) = Whole(eventsPerSecond);
        return (count, interval / deliveriesPerEvent);
    }

    private static (int Rate, TimeSpan Interval) Whole(decimal eventsPerSecond)
    {
        for (var seconds = 1; seconds <= 10; seconds++)
        {
            var count = eventsPerSecond * seconds;
            if (count == decimal.Truncate(count) && count > 0)
            {
                return ((int)count, TimeSpan.FromSeconds(seconds));
            }
        }

        // A rate with no whole count in 10 s (0.17 per second) is one request every 1 / rate seconds.
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventsPerSecond);
        return (1, TimeSpan.FromSeconds((double)(1 / eventsPerSecond)));
    }

    private async Task<IResponse> SendAsync(IScenarioContext context)
    {
        var index = Interlocked.Increment(ref next);
        if (index >= plan.Deliveries.Count)
        {
            return Response.Fail(statusCode: "plan-exhausted", message: "The plan has no more deliveries.");
        }

        var delivery = plan.Deliveries[(int)index];
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/occupancy-events")
        {
            Content = new StringContent(delivery.Body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sensorToken.Current);
        tally.EventStarted();
        try
        {
            // Not cancelled when the scenario ends: a request in flight gets its answer, which the tally records, instead of a
            // cancellation that would look like a lost delivery. The client's own timeout bounds it.
            using var response = await clients.CreateClient(ClientName).SendAsync(request, CancellationToken.None);
            var asExpected = tally.RecordAnswer(delivery, (int)response.StatusCode);
            var code = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            return asExpected
                ? Response.Ok(statusCode: code)
                : Response.Fail(statusCode: code, message: $"{delivery.Kind}: expected {(int)delivery.Expected}");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // A request with no answer is a lost delivery: it counts against the kind, with no status, and as no answer.
            tally.RecordNoAnswer(delivery.Kind.ToString(), exception.GetType().Name);
            return Response.Fail(statusCode: "no-answer", message: exception.GetType().Name);
        }
    }
}
