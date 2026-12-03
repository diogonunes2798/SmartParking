using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Endpoints;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api;

/// <summary>
/// The API in variant H over the assembly's engine containers, connected to PostgreSQL as
/// the application role, with a random signing key per factory, the probe endpoints and a
/// controllable clock (it starts at the real time, so tokens and tests that ignore it are unaffected).
/// </summary>
public sealed class ApiFactory(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : WebApplicationFactory<Program>
{
    public TestTokens Tokens { get; } = new(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    /// <summary>The API's <see cref="TimeProvider"/>. JWT lifetimes still use the system clock (F1-REVIEW 5).</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Leaves the host's own <see cref="TimeProvider"/>, for tests of the configured clock.</summary>
    public bool KeepHostClock { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        PersonalDataTestKeys.Apply(builder);
        builder.UseSetting("Persistence:Variant", "H");
        builder.UseSetting("ConnectionStrings:Postgres", postgres.AppConnectionString);
        builder.UseSetting("ConnectionStrings:Mongo", mongo.ConnectionString);
        builder.UseSetting("ConnectionStrings:Redis", redis.ConnectionString);
        builder.UseSetting("Authentication:Jwt:Issuer", TestTokens.Issuer);
        builder.UseSetting("Authentication:Jwt:Audience", TestTokens.Audience);
        builder.UseSetting("Authentication:Jwt:SigningKey", Tokens.SigningKey);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEndpoint, ProbeEndpoints>();
            if (!KeepHostClock)
            {
                services.AddSingleton<TimeProvider>(Clock);
            }
        });
    }
}
