extern alias simulator;

using Parking.IntegrationTests.Api;
using simulator::Parking.Simulator.Sending;

namespace Parking.IntegrationTests.SchemaEvolution;

/// <summary>
/// I3 (spec section 12; F6-I3): the change of I1, a new sensor type at the nominal rate, in V-PG and V-MG. Pass or fail
/// only, on the in-process test server for 10 s; the compared measurements are those of scripts/run-i3.ps1 against the
/// compose. Neither variant needs a migration, an index or a restart for it: the type is text and the metadata is
/// schemaless (JSON in V-PG, a document in V-MG), so the events of both types are accepted from the first to the last.
/// A 202 of the new type already means its slot state was written, in the same transaction as the event, so there is
/// nothing to project and wait for as in H. Runs alone: the probe's one second limit must not depend on what else the machine is doing.
/// </summary>
[Collection(AloneDefinition.Name)]
[Trait("Category", "Integration")]
[Trait("Scenario", "I3")]
public abstract class NewSensorTypeMonolithicScenarios(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Send_NewSensorTypeIntroducedUnderLoad_NoProbeAndNoEventFails()
    {
        using var api = factory.CreateClient();
        var load = new SensorLoad(api, new IssuerTokens(factory.Tokens.SigningKey, TimeProvider.System), TimeProvider.System);

        var result = await load.RunAsync(
            new SendOptions(17, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(4), 5, 3, TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1)),
            Ct);

        Assert.True(result.Failures.Count == 0, string.Join(Environment.NewLine, result.Failures));
        Assert.Equal((0d, 0, 0), (result.UnavailableSeconds, result.Probe.FailedRequests, result.Load.Failed));
        Assert.Equal(result.Load.Sent, result.Load.Accepted);
        Assert.Equal(170, result.Load.Sent);
        Assert.Equal(100, result.Probe.Ticks);
        Assert.Equal(3, result.NewSensors);
        Assert.True(result.Load.NewTypeAccepted > 10, $"{result.Load.NewTypeAccepted} events of the new type");
        // The change ends at the first accepted event of the new type, a moment after it starts.
        Assert.NotNull(result.FirstNewTypeAcceptedAfterSeconds);
        Assert.InRange(result.FirstNewTypeAcceptedAfterSeconds.Value, 0, 2);
        // The latency of the old type is measured on both sides of the change.
        Assert.True(result.Latency.BeforeCount > 0 && result.Latency.AfterCount > 0, $"{result.Latency}");
    }
}
