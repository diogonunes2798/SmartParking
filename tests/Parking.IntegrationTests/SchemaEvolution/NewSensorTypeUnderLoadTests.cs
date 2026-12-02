extern alias simulator;

using Parking.IntegrationTests.Api;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;
using simulator::Parking.Simulator.Sending;

namespace Parking.IntegrationTests.SchemaEvolution;

/// <summary>Runs alone: the probe's one second limit must not depend on what else the machine is doing.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AloneDefinition
{
    public const string Name = "Alone";
}

/// <summary>
/// I1 (spec section 12; F4-I1): a new sensor type at the nominal rate with 0 s of unavailability.
/// Pass or fail only, on the in-process test server for 10 s; the measured run is
/// scripts/run-i1.ps1 against the compose. The sender and probe are those the script uses.
/// </summary>
[Collection(AloneDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class NewSensorTypeUnderLoadTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Scenario", "I1")]
    public async Task Send_NewSensorTypeIntroducedUnderLoad_NoProbeAndNoEventFails()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        await world.Redis.StringSetAsync(world.ReadyKey, "1");
        using var api = world.Api.CreateClient();
        var load = new SensorLoad(api, new IssuerTokens(world.Factory.Tokens.SigningKey, TimeProvider.System), TimeProvider.System);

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
        // The new type reaches the availability state like the old one.
        await ProjectionWorld.DrainAsync(world.Projector(), Ct);
        foreach (var slot in result.NewSlotIds)
        {
            Assert.True((await world.Redis.HashGetAsync($"slot:{slot}", "eventId")).HasValue);
        }
    }
}
