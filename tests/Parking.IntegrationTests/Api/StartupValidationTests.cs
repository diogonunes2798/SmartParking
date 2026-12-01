using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace Parking.IntegrationTests.Api;

[Trait("Category", "Integration")]
public sealed class StartupValidationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("1")]
    [InlineData("h")]
    [InlineData("Hybrid")]
    public void Start_WithUnknownPersistenceVariant_Fails(string variant)
    {
        using var misconfigured = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Persistence:Variant", variant));

        var exception = Assert.Throws<InvalidOperationException>(() => misconfigured.CreateClient());

        Assert.Contains("Persistence:Variant", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("too-short-key")]
    public void Start_WithMissingOrShortSigningKey_Fails(string signingKey)
    {
        using var misconfigured = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Jwt:SigningKey", signingKey));

        var exception = Assert.Throws<OptionsValidationException>(() => misconfigured.CreateClient());

        Assert.Contains("SigningKey", exception.Message, StringComparison.Ordinal);
    }
}
