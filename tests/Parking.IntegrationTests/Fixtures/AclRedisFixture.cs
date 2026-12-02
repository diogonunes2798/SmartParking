using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// A Redis of its own loaded from <c>deploy/redis/users.acl.template</c>, the file the compose
/// entrypoint renders, with test passwords: the tests run the application's flows as the real users,
/// with the production key names, and read <c>ACL LOG</c> to see what Redis denied (F3 step 12d). Not
/// shared with the other tests: it uses the default keys and group names.
/// </summary>
public sealed class AclRedisFixture : IAsyncLifetime
{
    public const string DefaultPassword = "default-password-for-tests";
    public const string ApiPassword = "api-password-for-tests";
    public const string WorkersPassword = "workers-password-for-tests";

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("parking-acl-");
    private RedisContainer container = null!;

    public IConnectionMultiplexer Admin { get; private set; } = null!;

    public string ConnectionStringFor(string user, string password, bool allowAdmin = false) =>
        $"{container.Hostname}:{container.GetMappedPublicPort(6379)},user={user},password={password},abortConnect=false,connectTimeout=4000,syncTimeout=4000"
        + (allowAdmin ? ",allowAdmin=true" : string.Empty);

    public string Api => ConnectionStringFor("parking_api", ApiPassword);

    public string Workers => ConnectionStringFor("parking_workers", WorkersPassword);

    public async ValueTask InitializeAsync()
    {
        var template = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "deploy", "redis", "users.acl.template"));
        var rendered = template
            .Replace("__REDIS_PASSWORD__", DefaultPassword, StringComparison.Ordinal)
            .Replace("__REDIS_API_PASSWORD__", ApiPassword, StringComparison.Ordinal)
            .Replace("__REDIS_WORKERS_PASSWORD__", WorkersPassword, StringComparison.Ordinal);
        if (rendered.Contains("__", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("users.acl.template has a placeholder this fixture does not render.");
        }

        await File.WriteAllTextAsync(Path.Combine(directory.FullName, "users.acl"), rendered);
        container = new RedisBuilder(TestImages.Redis)
            .WithBindMount(directory.FullName, "/acl", AccessMode.ReadOnly)
            .WithCommand("--aclfile", "/acl/users.acl")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
            .Build();
        await container.StartAsync();
        Admin = await ConnectionMultiplexer.ConnectAsync(ConnectionStringFor("default", DefaultPassword, allowAdmin: true));
    }

    public async ValueTask DisposeAsync()
    {
        if (Admin is not null)
        {
            await Admin.DisposeAsync();
        }

        await container.DisposeAsync();
        directory.Delete(recursive: true);
    }

    private static string RepositoryRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "Parking.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new InvalidOperationException("Parking.slnx not found above the test output directory.");
    }
}
