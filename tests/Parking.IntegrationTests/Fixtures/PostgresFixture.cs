using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Infrastructure.Postgres;
using Testcontainers.PostgreSql;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// One PostgreSQL + PostGIS container per test assembly. Single node, no TLS
/// (decision F1-TC): replication and TLS are proved on the compose environment.
/// The migrations run once, as the owner role (decision F2-MIG); <c>parking_app</c> is
/// created as in <c>deploy/postgres/initdb/20-roles.sh</c>, and the code under test connects as it.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string AppRole = "parking_app";

    public const string AppPrivilegesRole = "parking_app_rw";

    private readonly string appPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private readonly PostgreSqlContainer container = new PostgreSqlBuilder(TestImages.PostgreSql)
        .WithDatabase("parking")
        .Build();

    /// <summary>Data source of the owner role, for assertions on the catalog and the data.</summary>
    public NpgsqlDataSource DataSource { get; private set; } = null!;

    /// <summary>Connection string of the owner role.</summary>
    public string ConnectionString => container.GetConnectionString();

    /// <summary>Connection string of the application role.</summary>
    public string AppConnectionString => new NpgsqlConnectionStringBuilder(ConnectionString)
    {
        Username = AppRole,
        Password = appPassword,
    }.ConnectionString;

    /// <summary>
    /// The PostgreSQL infrastructure as the API registers it, connected as the application role. Each <see cref="CreateScope"/>
    /// is one unit of work, like one request.
    /// </summary>
    public ServiceProvider Services { get; private set; } = null!;

    public AsyncServiceScope CreateScope() => Services.CreateAsyncScope();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        DataSource = NpgsqlDataSource.Create(container.GetConnectionString());

        // As deploy/postgres/initdb/20-roles.sh: the privileges come from the migration (F2-AUDIT).
        await using (var command = DataSource.CreateCommand(
            $"""
            CREATE ROLE {AppPrivilegesRole} NOLOGIN;
            CREATE ROLE {AppRole} WITH LOGIN PASSWORD '{appPassword}';
            GRANT {AppPrivilegesRole} TO {AppRole};
            """))
        {
            await command.ExecuteNonQueryAsync();
        }

        await ParkingDatabase.MigrateAsync(ConnectionString, CancellationToken.None);

        Services = new ServiceCollection()
            .AddLogging()
            .AddPostgresInfrastructure(AppConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    public async ValueTask DisposeAsync()
    {
        if (Services is not null)
        {
            await Services.DisposeAsync();
        }

        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        await container.DisposeAsync();
    }
}
