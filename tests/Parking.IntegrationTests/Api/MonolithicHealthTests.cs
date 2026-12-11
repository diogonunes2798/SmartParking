using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>V-MG: ready on MongoDB alone, the write concern of the rules, and what a client sees when a write is not confirmed.</summary>
[Trait("Category", "Integration")]
public sealed class MonolithicHealthTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ready_VariantVmgWithOnlyMongo_ReturnsOk()
    {
        await using var factory = new VmgApiFactory(postgres, mongo, redis);
        await using var vmg = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Postgres", string.Empty);
            builder.UseSetting("ConnectionStrings:Redis", string.Empty);
        });
        using var client = vmg.CreateClient();

        using var response = await client.GetAsync("/health/ready", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Database_DefaultConfiguration_IsMajorityJournaledFromPrimary()
    {
        await using var factory = new VmgApiFactory(postgres, mongo, redis);

        var settings = factory.Services.GetRequiredService<IMongoDatabase>().Settings;

        Assert.Equal(WriteConcern.WMajority.W, settings.WriteConcern.W);
        Assert.True(settings.WriteConcern.Journal);
        Assert.Equal(TimeSpan.FromSeconds(5), settings.WriteConcern.WTimeout);
        Assert.Equal(ReadPreference.Primary, settings.ReadPreference);
    }

    /// <summary>
    /// A command whose write no majority confirms is not reported as done: the client gets a ProblemDetails
    /// error (500, as any store failure in every variant) and may try again. V-PG and H answer such a commit as a
    /// success of uncertain durability; the difference is decision 51 and what I3 measures.
    /// </summary>
    [Fact]
    public async Task Command_WriteConcernThatCannotBeConfirmed_IsAnsweredWithAProblemNotSuccess()
    {
        await using var factory = new VmgApiFactory(postgres, mongo, redis);
        await using var unconfirmed = factory.WithWebHostBuilder(builder => builder.UseSetting("Mongo:WriteConcern:W", "2"));
        using var client = unconfirmed.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", factory.Tokens.Create(["ParkOperator"]));

        using var response = await client.PostAsJsonAsync("/api/v1/parks",
            new { name = "P", latitude = 38.7, longitude = -9.1, capacity = 1, type = "Garage", operatorId = Guid.NewGuid(), zoneId = Guid.NewGuid() }, Ct);

        Assert.False(response.IsSuccessStatusCode, $"answered {(int)response.StatusCode}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }
}
