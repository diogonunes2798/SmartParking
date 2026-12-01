using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Parking.IntegrationTests.Api;

[Trait("Category", "Integration")]
public sealed class HealthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // Nothing listens on port 1; a short connect timeout keeps the test fast.
    private const string UnreachableRedis = "127.0.0.1:1,connectTimeout=500";

    [Fact]
    public async Task Live_WithoutToken_ReturnsOk()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/live", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_VariantHWithAllEnginesUp_ReturnsOk()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_WithRedisUnreachable_Returns503AndLiveStaysOk()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var degraded = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Redis", UnreachableRedis));
        using var client = degraded.CreateClient();

        using var ready = await client.GetAsync("/health/ready", ct);
        using var live = await client.GetAsync("/health/live", ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    [Fact]
    public async Task Ready_VariantVpgWithOnlyPostgres_ReturnsOk()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var vpg = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Persistence:Variant", "VPG");
            builder.UseSetting("ConnectionStrings:Mongo", string.Empty);
            builder.UseSetting("ConnectionStrings:Redis", UnreachableRedis);
        });
        using var client = vpg.CreateClient();

        using var response = await client.GetAsync("/health/ready", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
