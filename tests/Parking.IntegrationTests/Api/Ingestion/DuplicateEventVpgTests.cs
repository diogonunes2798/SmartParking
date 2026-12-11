using System.Net;

using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="DuplicateEventScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class DuplicateEventVpgTests(VpgApiFactory factory) : DuplicateEventScenarios(factory), IClassFixture<VpgApiFactory>
{
    [Fact]
    public async Task Submit_EventStoreRefusesTheWrite_Returns503Unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(Api, ct);
        using var client = IngestionApi.SensorClient(Api);
        var eventId = Guid.CreateVersion7();
        await ExecuteAsync("REVOKE INSERT ON ingest.occupancy_events FROM parking_app_rw", ct);
        try
        {
            using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), ct);

            await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "ingestion.unavailable", ct);
            Assert.Null(await Api.IngestionLog.FindAsync(eventId, ct));
        }
        finally
        {
            await ExecuteAsync("GRANT INSERT ON ingest.occupancy_events TO parking_app_rw", ct);
        }
    }

    private async Task ExecuteAsync(string sql, CancellationToken ct)
    {
        await using var command = ((IRelationalTestDatabase)Api.Database).DataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(ct);
    }
}
