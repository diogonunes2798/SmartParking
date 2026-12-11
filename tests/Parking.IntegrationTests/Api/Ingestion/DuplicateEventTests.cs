using System.Net;
using Microsoft.AspNetCore.Hosting;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="DuplicateEventScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class DuplicateEventTests(ApiFactory factory, PostgresFixture postgres, MongoFixture mongo, RedisFixture redis) : DuplicateEventScenarios(factory), IClassFixture<ApiFactory>
{
    private const string UnreachableMongo = "mongodb://127.0.0.1:1/?directConnection=true&serverSelectionTimeoutMS=500&connectTimeoutMS=500";

    [Fact]
    public async Task Submit_MongoUnreachable_Returns503Unavailable()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, slotId, sensorId) = await IngestionApi.NewSlotWithSensorAsync(Api, ct);
        await using var downFactory = new ApiFactory(postgres, mongo, redis);
        await using var down = downFactory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:Mongo", UnreachableMongo));
        using var client = down.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", downFactory.Tokens.Create(["Sensor"]));
        var eventId = Guid.CreateVersion7();

        using var response = await IngestionApi.PostRawAsync(client, IngestionApi.EventJson(eventId, sensorId, slotId), ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "ingestion.unavailable", ct);
        Assert.Null(await IngestionApi.StoredEventAsync(mongo, eventId, ct));
    }
}
