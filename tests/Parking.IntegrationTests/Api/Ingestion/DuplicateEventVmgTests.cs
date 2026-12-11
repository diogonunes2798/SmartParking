using System.Net;
using MongoDB.Bson;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="DuplicateEventScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class DuplicateEventVmgTests(VmgApiFactory factory) : DuplicateEventScenarios(factory), IClassFixture<VmgApiFactory>
{
    [Fact]
    public async Task Submit_EventStoreRefusesTheWrite_Returns503Unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(Api, ct);
        using var client = IngestionApi.SensorClient(Api);
        var eventId = Guid.CreateVersion7();
        var database = (VmgDatabase)Api.Database;
        await database.ValidateAsync("occupancy_events", new BsonDocument("refused", true), ct);
        try
        {
            using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), ct);

            await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "ingestion.unavailable", ct);
            Assert.Null(await Api.IngestionLog.FindAsync(eventId, ct));
            Assert.False(await Api.IngestionLog.TouchedStateAsync(eventId, slotId, ct));
        }
        finally
        {
            await database.ValidateAsync("occupancy_events", [], ct);
        }
    }
}
