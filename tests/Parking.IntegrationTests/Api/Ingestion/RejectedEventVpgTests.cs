using System.Net;

using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="RejectedEventScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class RejectedEventVpgTests(VpgApiFactory factory) : RejectedEventScenarios(factory), IClassFixture<VpgApiFactory>
{
    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_InvalidEventWithTheRejectionStoreRefusing_StillReturns400()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = IngestionApi.SensorClient(Api);
        await ExecuteAsync("REVOKE INSERT ON ingest.rejected_events FROM parking_app_rw", ct);
        try
        {
            using var response = await IngestionApi.PostRawAsync(client, "{not json", ct);

            await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        }
        finally
        {
            await ExecuteAsync("GRANT INSERT ON ingest.rejected_events TO parking_app_rw", ct);
        }
    }

    private async Task ExecuteAsync(string sql, CancellationToken ct)
    {
        await using var command = ((IRelationalTestDatabase)Api.Database).DataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(ct);
    }
}
