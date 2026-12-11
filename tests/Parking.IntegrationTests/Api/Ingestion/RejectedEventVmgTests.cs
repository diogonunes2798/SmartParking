using System.Net;
using MongoDB.Bson;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="RejectedEventScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class RejectedEventVmgTests(VmgApiFactory factory) : RejectedEventScenarios(factory), IClassFixture<VmgApiFactory>
{
    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_InvalidEventWithTheRejectionStoreRefusing_StillReturns400()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = IngestionApi.SensorClient(Api);
        var database = (VmgDatabase)Api.Database;
        await database.ValidateAsync("rejected_events", new BsonDocument("refused", true), ct);
        try
        {
            using var response = await IngestionApi.PostRawAsync(client, "{not json", ct);

            await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
        }
        finally
        {
            await database.ValidateAsync("rejected_events", [], ct);
        }
    }
}
