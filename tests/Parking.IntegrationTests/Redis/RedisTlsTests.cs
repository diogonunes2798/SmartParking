using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Microsoft.Extensions.DependencyInjection;
using Parking.Infrastructure.Redis;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Parking.IntegrationTests.Redis;

/// <summary>
/// The Redis connection of the hosts through <c>Redis:TlsCaFile</c> (RNF-06, F3 step 12d): a Redis
/// that only accepts TLS, with a certificate from a throw-away CA. The right CA connects, a wrong CA
/// is refused, and the right CA with a host name the certificate does not cover is refused.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "L2")]
public sealed class RedisTlsTests : IAsyncLifetime
{
    private readonly TestPki pki = new();
    private readonly DirectoryInfo directory = MountableDirectory.Create("parking-redis-tls-");
    private RedisContainer container = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // The certificate names localhost and 127.0.0.1 only; "other-host" is not covered.
        var (certificate, key) = pki.IssueServer(["localhost"], ["127.0.0.1"]);
        var tls = Directory.CreateDirectory(Path.Combine(directory.FullName, "tls"));
        await File.WriteAllTextAsync(Path.Combine(tls.FullName, "server.crt"), certificate, Ct);
        await File.WriteAllTextAsync(Path.Combine(tls.FullName, "server.key"), key, Ct);
        await File.WriteAllTextAsync(Path.Combine(tls.FullName, "ca.crt"), pki.CaPem, Ct);
        container = new RedisBuilder(TestImages.Redis)
            .WithBindMount(tls.FullName, "/tls", AccessMode.ReadOnly)
            .WithCommand("--port", "0", "--tls-port", "6379", "--tls-cert-file", "/tls/server.crt", "--tls-key-file", "/tls/server.key", "--tls-ca-cert-file", "/tls/ca.crt", "--tls-auth-clients", "no")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
            .Build();
        await container.StartAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await container.DisposeAsync();
        pki.Dispose();
        directory.Delete(recursive: true);
    }

    [Fact]
    public async Task Connect_WithTheCa_PingsOverTls()
    {
        await using var services = Services(host: "localhost", CaFile(pki));

        var pong = await Ping(services);

        Assert.True(pong >= TimeSpan.Zero);
    }

    [Fact]
    public async Task Connect_WithAnotherCa_IsRefused()
    {
        using var other = new TestPki("Another CA");
        await using var services = Services(host: "localhost", CaFile(other));

        await Assert.ThrowsAnyAsync<Exception>(() => Ping(services));
    }

    [Fact]
    public async Task Connect_ToAHostNameTheCertificateDoesNotCover_IsRefused()
    {
        // Same server, same CA, but the client expects the certificate of "other-host".
        await using var services = Services(host: "127.0.0.1", CaFile(pki), sslHost: "other-host");

        await Assert.ThrowsAnyAsync<Exception>(() => Ping(services));
    }

    [Fact]
    public void Register_MissingCaFile_FailsAtStartup()
    {
        var missing = Path.Combine(directory.FullName, "missing.crt");

        Assert.Throws<FileNotFoundException>(() => Services(host: "localhost", missing));
    }

    private static async Task<TimeSpan> Ping(ServiceProvider services)
    {
        var connection = await services.GetRequiredService<RedisConnection>().GetAsync(Ct);
        return await connection.GetDatabase().PingAsync().WaitAsync(TimeSpan.FromSeconds(8), Ct);
    }

    private string CaFile(TestPki authority)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}.crt");
        File.WriteAllText(path, authority.CaPem);
        return path;
    }

    private ServiceProvider Services(string host, string caFile, string? sslHost = null)
    {
        var connectionString = $"{host}:{container.GetMappedPublicPort(6379)},ssl=true,abortConnect=false,connectTimeout=4000,syncTimeout=4000"
            + (sslHost is null ? string.Empty : $",sslHost={sslHost}");
        return new ServiceCollection()
            .AddLogging()
            .AddRedisInfrastructure(connectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3), tlsCaFile: caFile)
            .BuildServiceProvider();
    }
}
