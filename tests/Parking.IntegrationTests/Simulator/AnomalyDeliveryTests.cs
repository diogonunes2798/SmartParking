extern alias simulator;

using System.Net;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Projection;
using simulator::Parking.Simulator.Anomalies;
using simulator::Parking.Simulator.Generation;
using simulator::Parking.Simulator.Profiles;
using simulator::Parking.Simulator.Sending;

namespace Parking.IntegrationTests.Simulator;

/// <summary>The simulator's anomalies against the real API: what the server counts is what the plan says (F5 step 4).</summary>
[Trait("Category", "Integration")]
public sealed class AnomalyDeliveryTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Send_PlannedAnomalies_AreAnsweredAndStoredAsPlanned()
    {
        await using var world = new ProjectionWorld(postgres, mongo, redis);
        using var operatorClient = world.OperatorClient();
        var catalog = new ApiCatalog(operatorClient, world.Factory.Tokens.Create(["ParkOperator"]));
        var parkId = await catalog.CreateParkAsync("Anomalies", 7, Ct);
        var slots = new List<ProfiledSlot>();
        for (var i = 0; i < 6; i++)
        {
            var sensor = await catalog.RegisterAsync(parkId, $"A-{i}", "magnetic-v1", Ct);
            slots.Add(new ProfiledSlot(new SimulatedSlot(sensor.SlotId, sensor.SensorId), i % 3));
        }

        var fresh = await catalog.RegisterAsync(parkId, "NEW-0", LoadStream.NewSensorType, Ct);
        List<ProfiledSlot> added = [new(new SimulatedSlot(fresh.SlotId, fresh.SensorId), 0)];
        var window = TimeSpan.FromMinutes(20);
        var profile = DemandProfiles.Generate(new ProfileOptions(7, new DateTimeOffset(2027, 1, 4, 0, 0, 0, TimeSpan.Zero), 1, 3));
        var reports = new ReportOptions(7, TimeSpan.FromSeconds(30), Duration: window);
        var events = LoadStream.WithNewSensors(
            [.. ProfiledHistory.Events(profile, slots, reports)], profile, added, reports, profile.Start + (window / 2));
        // Higher rates than a run's, so every invalid kind is sent.
        var plan = AnomalyPlanner.Plan(events, new AnomalyOptions(Seed: 7, DuplicatePerMille: 50, LatePerMille: 20, InvalidPerMille: 50));
        // The API refuses instants ahead of its clock.
        var shift = world.Factory.Clock.GetUtcNow() - window - profile.Start;

        using var sensorClient = world.SensorClient();
        var answers = new Dictionary<HttpStatusCode, int>();
        foreach (var delivery in plan.Deliveries)
        {
            using var content = new StringContent(DeliveryBody.Write(delivery, shift), Encoding.UTF8, "application/json");
            using var response = await sensorClient.PostAsync("/api/v1/occupancy-events", content, Ct);
            answers[response.StatusCode] = answers.GetValueOrDefault(response.StatusCode) + 1;
        }

        var duplicates = plan.Deliveries.Count(d => d.Kind == DeliveryKind.Duplicate);
        var invalid = plan.Deliveries.Count(d => d.Kind == DeliveryKind.Invalid);
        Assert.Equal(events.Count, answers[HttpStatusCode.Accepted]);
        Assert.Equal(duplicates, answers[HttpStatusCode.OK]);
        Assert.Equal(invalid, answers[HttpStatusCode.BadRequest]);
        var rejected = await mongo.Client.GetDatabase(world.Database).GetCollection<BsonDocument>("rejected_events")
            .Find(new BsonDocument()).ToListAsync(Ct);
        var expectedCodes = plan.Deliveries.Where(d => d.Kind == DeliveryKind.Invalid).CountBy(d => DeliveryBody.ExpectedCode(d.Invalid!.Value)).ToDictionary();
        Assert.Equal(expectedCodes, rejected.CountBy(r => r["code"].AsString).ToDictionary());
        var stored = await world.Events.Find(new BsonDocument()).ToListAsync(Ct);
        Assert.Equal(events.Count, stored.Count);
        Assert.Equal(events.Count(e => e.SensorType == LoadStream.NewSensorType), stored.Count(e => e["sensorType"] == LoadStream.NewSensorType));
    }
}
