using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Testcontainers.MongoDb;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// A MongoDB of its own with authorisation on, a <c>parking_app</c> user with no roles (as the
/// compose's init script creates it) and <c>deploy/mongo/parking-roles.js</c> applied, the file the
/// compose runs (F3 step 12d). Standalone, not a replica set: the role does not depend on it.
/// </summary>
public class AuthMongoFixture : IAsyncLifetime
{
    public const string RootPassword = "root-password-for-tests";
    public const string AppPassword = "app-password-for-tests";

    private readonly DirectoryInfo directory = MountableDirectory.Create("parking-mongo-roles-");
    private MongoDbContainer container = null!;

    /// <summary>The file of deploy/mongo that defines the role; the container always sees it as parking-roles.js.</summary>
    protected virtual string RolesScript => "parking-roles.js";

    public string AppConnectionString => $"mongodb://parking_app:{AppPassword}@{container.Hostname}:{container.GetMappedPublicPort(27017)}/?authSource=admin";

    public string RootConnectionString => $"mongodb://root:{RootPassword}@{container.Hostname}:{container.GetMappedPublicPort(27017)}/?authSource=admin";

    public async ValueTask InitializeAsync()
    {
        File.Copy(Path.Combine(RepositoryRoot(), "deploy", "mongo", RolesScript), Path.Combine(directory.FullName, "parking-roles.js"));
        container = new MongoDbBuilder(TestImages.MongoDb)
            .WithUsername("root")
            .WithPassword(RootPassword)
            .WithBindMount(directory.FullName, "/roles", AccessMode.ReadOnly)
            .Build();
        await container.StartAsync();

        await RunAsync("--eval", $"db.getSiblingDB('admin').createUser({{ user: 'parking_app', pwd: '{AppPassword}', roles: [] }})");
        await ApplyRolesAsync();
    }

    /// <summary>Runs parking-roles.js as root; returns its output.</summary>
    public Task<string> ApplyRolesAsync() => RunAsync("--file", "/roles/parking-roles.js");

    public async ValueTask DisposeAsync()
    {
        await container.DisposeAsync();
        directory.Delete(recursive: true);
        GC.SuppressFinalize(this);
    }

    private async Task<string> RunAsync(string flag, string argument)
    {
        var result = await container.ExecAsync(["mongosh", "--quiet", "-u", "root", "-p", RootPassword, "--authenticationDatabase", "admin", flag, argument]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"mongosh failed ({result.ExitCode}): {result.Stderr} {result.Stdout}");
        }

        return result.Stdout;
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
