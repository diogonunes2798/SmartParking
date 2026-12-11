using Parking.IntegrationTests.Api.Ingestion;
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
public class ApiFactory(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis)
    : WebApplicationFactory<Program>
{
    /// <summary>The relational database the API of this factory uses.</summary>
    public virtual ITestDatabase Database { get; } = postgres;

    /// <summary>Whether a command's events go through the outbox (H) or are applied at once, with none written (Q1).</summary>
    public virtual bool PublishesDomainEvents => true;

    /// <summary>What the variant keeps of the events posted to this factory.</summary>
    public virtual IIngestionLog IngestionLog => new MongoIngestionLog(mongo, redis);

    /// <summary>The expected outbox types of the variant: those given, or none.</summary>
    public string[] Published(params string[] types) => PublishesDomainEvents ? types : [];

    /// <summary>
    /// The payments a command must have left in the revenue summaries by the time it answers: all of them
    /// where it applies them itself, none in H, where only a projector does and no test host runs one.
    /// </summary>
    public long RevenueWrittenByCommand(long payments) => PublishesDomainEvents ? 0 : payments;

    public TestTokens Tokens { get; } = new(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    /// <summary>The API's <see cref="TimeProvider"/>. JWT lifetimes still use the system clock (F1-REVIEW 5).</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Sets <c>Clock:Offset</c> and leaves the host its own clock instead of <see cref="Clock"/>.</summary>
    public string? ClockOffset { get; init; }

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

        if (ClockOffset is not null)
        {
            builder.UseSetting("Clock:Offset", ClockOffset);
        }

        ConfigureVariant(builder);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEndpoint, ProbeEndpoints>();
            if (ClockOffset is null)
            {
                services.AddSingleton<TimeProvider>(Clock);
            }
        });
    }

    /// <summary>The settings of another variant, applied over those of H.</summary>
    protected virtual void ConfigureVariant(IWebHostBuilder builder)
    {
    }
}
