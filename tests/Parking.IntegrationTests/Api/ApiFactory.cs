using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Parking.Api.Endpoints;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>
/// The API in variant H over the assembly's engine containers, with a random
/// signing key per factory and the probe endpoints registered.
/// </summary>
public sealed class ApiFactory(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : WebApplicationFactory<Program>
{
    public TestTokens Tokens { get; } = new(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Persistence:Variant", "H");
        builder.UseSetting("ConnectionStrings:Postgres", postgres.AppConnectionString);
        builder.UseSetting("ConnectionStrings:Mongo", mongo.ConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", redis.ConnectionString);
        builder.UseSetting("Authentication:Jwt:Issuer", TestTokens.Issuer);
        builder.UseSetting("Authentication:Jwt:Audience", TestTokens.Audience);
        builder.UseSetting("Authentication:Jwt:SigningKey", Tokens.SigningKey);

        builder.ConfigureTestServices(services => services.AddSingleton<IEndpoint, ProbeEndpoints>());
    }
}
