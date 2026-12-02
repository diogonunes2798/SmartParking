using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>
/// security.md and RNF-06 (F3 step 12e): outside Development the API sends HSTS on HTTPS and
/// redirects plain HTTP to HTTPS, except the health endpoints, which the container's own healthcheck
/// reads on a loopback-only HTTP port. The factory runs in Development, so these tests ask for
/// Production; the existing tests, in Development, are not redirected.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "L2")]
public sealed class HttpsPolicyTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Production_HttpRequest_IsRedirectedToHttps()
    {
        await using var factory = ProductionFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("http://api.parking.test/api/v1/availability?parkId=00000000-0000-0000-0000-000000000001", Ct);

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal("https://api.parking.test:8443/api/v1/availability?parkId=00000000-0000-0000-0000-000000000001", response.Headers.Location?.ToString());
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Production_HealthEndpointsOverHttp_AreNotRedirected(string path)
    {
        await using var factory = ProductionFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync($"http://127.0.0.1{path}", Ct);

        Assert.NotEqual(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable, $"{response.StatusCode}");
    }

    [Fact]
    public async Task Production_HttpsResponse_CarriesStrictTransportSecurity()
    {
        await using var factory = ProductionFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("https://api.parking.test/health/live", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Strict-Transport-Security", out var values));
        Assert.Equal("max-age=31536000", values!.Single());
    }

    [Fact]
    public async Task Development_HttpRequest_IsNotRedirected()
    {
        await using var factory = new ApiFactory(postgres, mongo, redis).WithWebHostBuilder(builder => builder.UseSetting("https_port", "8443"));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("http://api.parking.test/health/live", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    private WebApplicationFactory<Program> ProductionFactory() =>
        new ApiFactory(postgres, mongo, redis).WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("https_port", "8443");
        });
}
