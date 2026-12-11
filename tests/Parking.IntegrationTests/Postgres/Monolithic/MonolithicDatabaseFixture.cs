using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Infrastructure.Postgres;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// One database of V-PG per test class, in the assembly's PostgreSQL container: a database per test would
/// leave a pool of idle connections each and exhaust the server's. Tests of a class run one at a time
/// and start from empty tables.
/// </summary>
public sealed class MonolithicDatabaseFixture(PostgresFixture postgres) : IAsyncLifetime
{
    public ServiceProvider Services { get; private set; } = null!;

    /// <summary>Connection string of the application role to this database.</summary>
    public string ConnectionString { get; private set; } = null!;

    /// <summary>The owner role, for assertions and for emptying the tables.</summary>
    public NpgsqlDataSource Owner { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var database = $"vpg_{Guid.NewGuid():n}";
        var connection = await postgres.CreateMonolithicDatabaseAsync(database, CancellationToken.None);
        ConnectionString = connection;
        Owner = NpgsqlDataSource.Create(postgres.OwnerConnectionStringFor(database));
        Services = new ServiceCollection()
            .AddLogging()
            .AddPostgresInfrastructure(connection, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddPostgresMonolithicIngestion()
            .AddPostgresMonolithicAvailability()
            .AddPostgresMonolithicCommands()
            .BuildServiceProvider();
    }

    public async Task ExecuteAsync(string sql, CancellationToken ct)
    {
        await using var command = Owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        await Owner.DisposeAsync();
    }
}
