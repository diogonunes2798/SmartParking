using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NBomber.Contracts;
using NBomber.CSharp;
using Parking.Simulator.Sending;

namespace Parking.LoadTests;

/// <summary>
/// The other two kinds of request of the mixed load (E2 and E3), open model like the sensor events: availability reads of a
/// park and session opens by a driver. Their rates are a share of the sensor rate that the scenario fixes, so the mix is the
/// same at every scale. A session open takes the next candidate of the pool, so no two opens meet on a slot or a vehicle.
/// </summary>
internal sealed class MixScenarios(
    ScenarioDefinition definition, IReadOnlyList<Guid> parks, IReadOnlyList<SessionCandidate> candidates,
    IHttpClientFactory clients, TokenSource driverToken, IssuerTokens issuer, SimulatedClock clock, RunTally tally)
{
    private static readonly TimeSpan SessionLength = TimeSpan.FromHours(4);

    private long nextRead = -1;
    private long nextOpen = -1;

    public IReadOnlyList<ScenarioProps> Create()
    {
        var list = new List<ScenarioProps>();
        if (definition.AvailabilityRate > 0)
        {
            list.Add(Open(definition.Id + "-availability", definition.AvailabilityRate, ReadAsync));
        }

        if (definition.SessionOpenRate > 0)
        {
            list.Add(Open(definition.Id + "-sessions", definition.SessionOpenRate, OpenAsync));
        }

        return list;
    }

    private ScenarioProps Open(string name, decimal perSecond, Func<IScenarioContext, Task<IResponse>> run)
    {
        var (rate, interval) = EventScenario.Inject(perSecond);
        return Scenario.Create(name, run)
            .WithWarmUpDuration(definition.WarmUp)
            .WithLoadSimulations(Simulation.Inject(rate, interval, definition.Duration));
    }

    private async Task<IResponse> ReadAsync(IScenarioContext context)
    {
        // Parks in turn, so every park is read the same number of times (±1).
        var park = parks[(int)(Interlocked.Increment(ref nextRead) % parks.Count)];
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/availability?parkId={park}&vehicleType=Car");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", driverToken.Current);
        return await SendAsync(RunTally.Availability, request, 200);
    }

    private async Task<IResponse> OpenAsync(IScenarioContext context)
    {
        var index = Interlocked.Increment(ref nextOpen);
        if (index >= candidates.Count)
        {
            return Response.Fail(statusCode: "pool-exhausted", message: "The pool has no more candidates.");
        }

        var candidate = candidates[(int)index];
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions")
        {
            Content = JsonContent.Create(
                new { slotId = candidate.SlotId, vehicleId = candidate.VehicleId, plannedEndAt = clock.Now + SessionLength },
                options: new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", issuer.Create("Driver", candidate.UserId));
        return await SendAsync(RunTally.SessionOpen, request, 201);
    }

    private async Task<IResponse> SendAsync(string kind, HttpRequestMessage request, int expected)
    {
        tally.Started();
        try
        {
            using var response = await clients.CreateClient(EventScenario.ClientName).SendAsync(request, CancellationToken.None);
            var asExpected = (int)response.StatusCode == expected;
            var code = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            tally.Record(kind, asExpected, $"expected {expected}, got {code}");
            return asExpected ? Response.Ok(statusCode: code) : Response.Fail(statusCode: code, message: $"{kind}: expected {expected}");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            tally.RecordNoAnswer(kind, exception.GetType().Name);
            return Response.Fail(statusCode: "no-answer", message: exception.GetType().Name);
        }
    }
}
