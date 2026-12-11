using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Infrastructure.Postgres;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// A database of V-PG in the assembly's container, with the tables of that variant and the same fault
/// injection as the shared one.
/// </summary>
public sealed class VpgDatabase : IRelationalTestDatabase, IAsyncDisposable
{
    private readonly ServiceProvider services;

    private VpgDatabase(NpgsqlDataSource owner, string applicationConnectionString, ServiceProvider services) =>
        (DataSource, AppConnectionString, this.services) = (owner, applicationConnectionString, services);

    public NpgsqlDataSource DataSource { get; }

    public string AppConnectionString { get; }

    public static async Task<VpgDatabase> CreateAsync(PostgresFixture postgres, CancellationToken ct)
    {
        var name = $"vpg_{Guid.NewGuid():n}";
        // Small pools: one database per test class, and idle connections add up on the shared server.
        var application = new NpgsqlConnectionStringBuilder(await postgres.CreateMonolithicDatabaseAsync(name, ct)) { MaxPoolSize = 10 }.ConnectionString;
        var owner = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(postgres.OwnerConnectionStringFor(name)) { MaxPoolSize = 5 }.ConnectionString);
        await PostgresFixture.InstallFaultInjectionAsync(owner, ct);
        var services = new ServiceCollection()
            .AddLogging()
            .AddPostgresInfrastructure(application, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddPostgresMonolithicCommands()
            .BuildServiceProvider();
        return new VpgDatabase(owner, application, services);
    }

    public AsyncServiceScope CreateScope() => services.CreateAsyncScope();

    public Task FailPaymentsOfAsync(Guid sessionId, CancellationToken ct) => PostgresFixture.FailPaymentsOfAsync(DataSource, sessionId, ct);

    public Task StopFailingPaymentsOfAsync(Guid sessionId, CancellationToken ct) =>
        PostgresFixture.StopFailingPaymentsOfAsync(DataSource, sessionId, ct);

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        await DataSource.DisposeAsync();
    }
}
