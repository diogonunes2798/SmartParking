using System.Net;
using System.Net.Http.Headers;
using Parking.Api.Security;

namespace Parking.IntegrationTests.Api;

[Trait("Category", "Integration")]
public sealed class AuthenticationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public static TheoryData<string> AllRoles => [.. Roles.All];

    [Fact]
    public async Task Get_WithoutToken_Returns401Problem()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbeEndpoints.Authenticated, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized", ct);
        Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");
    }

    [Fact]
    public async Task Get_WithExpiredToken_Returns401Problem()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = factory.Tokens.Create([], expires: DateTimeOffset.UtcNow.AddMinutes(-5));

        using var response = await SendAsync(ProbeEndpoints.Authenticated, token, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized", ct);
    }

    [Fact]
    public async Task Get_WithTokenSignedByOtherKey_Returns401Problem()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = factory.Tokens.Create([], key: new string('k', 64));

        using var response = await SendAsync(ProbeEndpoints.Authenticated, token, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized", ct);
    }

    [Theory]
    [InlineData("other-issuer", TestTokens.Audience)]
    [InlineData(TestTokens.Issuer, "other-audience")]
    public async Task Get_WithForeignIssuerOrAudience_Returns401Problem(string issuer, string audience)
    {
        var ct = TestContext.Current.CancellationToken;
        var token = factory.Tokens.Create([], issuer: issuer, audience: audience);

        using var response = await SendAsync(ProbeEndpoints.Authenticated, token, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Unauthorized, "unauthorized", ct);
    }

    [Fact]
    public async Task Get_WithValidTokenAndNoRole_ReturnsOkOnAuthenticatedEndpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = factory.Tokens.Create([]);

        using var response = await SendAsync(ProbeEndpoints.Authenticated, token, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Get_WithRequiredRole_ReturnsOk(string role)
    {
        var ct = TestContext.Current.CancellationToken;
        var token = factory.Tokens.Create([role]);

        using var response = await SendAsync(ProbeEndpoints.ForRole(role), token, ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(AllRoles))]
    public async Task Get_WithEveryOtherRole_Returns403Problem(string role)
    {
        var ct = TestContext.Current.CancellationToken;
        var token = factory.Tokens.Create(Roles.All.Where(other => other != role));

        using var response = await SendAsync(ProbeEndpoints.ForRole(role), token, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden", ct);
    }

    [Fact]
    public async Task Get_WhenHandlerThrows_Returns500ProblemWithoutDetails()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(ProbeEndpoints.Throws, ct);

        await ProblemAssertions.AssertProblemAsync(response, HttpStatusCode.InternalServerError, "server-error", ct);
        Assert.DoesNotContain("secret internal detail", await response.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string token, CancellationToken ct)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, ct);
    }
}
