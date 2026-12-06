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
        var (rate, interval) = Inject(definition.EventsPerSecond);
        return Scenario.Create(definition.Id, SendAsync)
            .WithWarmUpDuration(definition.WarmUp)
            // The warm-up is a phase of its own in NBomber, before the measured duration, and its results are left out of the statistics.
            .WithLoadSimulations(Simulation.Inject(rate, interval, definition.Duration));
    }

    /// <summary>The whole-number rate over a whole number of seconds that makes the given rate: 8.5/s is 17 every 2 s.</summary>
    internal static (int Rate, TimeSpan Interval) Inject(decimal eventsPerSecond)
    {
        for (var seconds = 1; seconds <= 10; seconds++)
        {
            var count = eventsPerSecond * seconds;
            if (count == decimal.Truncate(count) && count > 0)
            {
                return ((int)count, TimeSpan.FromSeconds(seconds));
            }
        }

        throw new ArgumentOutOfRangeException(nameof(eventsPerSecond), "The rate must be a whole number of events over at most 10 s.");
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
        tally.Started();
        try
        {
            // Not cancelled when the scenario ends: a request in flight gets its answer, which the tally records, instead of a
            // cancellation that would look like a lost delivery. The client's own timeout bounds it.
            using var response = await clients.CreateClient(ClientName).SendAsync(request, CancellationToken.None);
            var asExpected = response.StatusCode == delivery.Expected;
            var code = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            tally.Record(delivery.Kind, asExpected, $"expected {(int)delivery.Expected}, got {(int)response.StatusCode}");
            return asExpected
                ? Response.Ok(statusCode: code)
                : Response.Fail(statusCode: code, message: $"{delivery.Kind}: expected {(int)delivery.Expected}");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // A request with no answer is a lost delivery: it counts against the kind, with no status.
            tally.Record(delivery.Kind, false, exception.GetType().Name);
            return Response.Fail(statusCode: "no-answer", message: exception.GetType().Name);
        }
    }
}
