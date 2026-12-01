using System.Net;
using Microsoft.AspNetCore.Hosting;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary>
/// F3-D2 (failure case 2): when MongoDB does not take the rejection, the API still answers 400.
/// The API runs against an unreachable MongoDB with a short server selection timeout.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RejectionStoreDownTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private const string UnreachableMongo = "mongodb://127.0.0.1:1/?directConnection=true&serverSelectionTimeoutMS=500&connectTimeoutMS=500";

    [Fact]
    [Trait("Scenario", "A4")]
    public async Task Submit_InvalidEventWithMongoDown_StillReturns400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new ApiFactory(postgres, mongo, redis);
        await using var down = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Mongo", UnreachableMongo));
        using var client = down.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", factory.Tokens.Create(["Sensor"]));

        using var response = await IngestionApi.PostRawAsync(client, "{not json", ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation-failed", ct);
    }
}
