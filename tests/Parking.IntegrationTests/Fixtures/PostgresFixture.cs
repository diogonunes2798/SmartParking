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
public sealed class PostgresFixture : IAsyncLifetime, IRelationalTestDatabase
{
    public const string AppRole = "parking_app";

    public const string AppPrivilegesRole = "parking_app_rw";

    private readonly string appPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private readonly PostgreSqlContainer container = new PostgreSqlBuilder(TestImages.PostgreSql)
        .WithDatabase("parking")
        // Many test classes keep databases of their own, each with idle pooled connections: the default of
        // 100 runs out. Only this container; the compose sets its own.
        .WithCommand("-c", "max_connections=300")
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
        await InstallFaultInjectionAsync(DataSource, CancellationToken.None);

        Services = new ServiceCollection()
            .AddLogging()
            .AddPostgresInfrastructure(AppConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    /// <summary>
    /// A separate database in the same container, migrated as the owner, for tests that must
    /// own the whole outbox (the publisher). Returns its application-role connection string.
    /// </summary>
    public async Task<string> CreateMigratedDatabaseAsync(string name, CancellationToken ct)
    {
        await using (var command = DataSource.CreateCommand($"CREATE DATABASE {name}"))
        {
            await command.ExecuteNonQueryAsync(ct);
        }

        await ParkingDatabase.MigrateAsync(new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString, ct);
        return new NpgsqlConnectionStringBuilder(AppConnectionString) { Database = name }.ConnectionString;
    }

    /// <summary>A separate database with the tables of V-PG on top of the shared ones, as the migrator of that variant leaves it.</summary>
    public async Task<string> CreateMonolithicDatabaseAsync(string name, CancellationToken ct)
    {
        await using (var command = DataSource.CreateCommand($"CREATE DATABASE {name}"))
        {
            await command.ExecuteNonQueryAsync(ct);
        }

        // Without pools: a migration's connection would otherwise stay idle for the rest of the run.
        var owner = new NpgsqlConnectionStringBuilder(OwnerConnectionStringFor(name)) { Pooling = false }.ConnectionString;
        await ParkingDatabase.MigrateAsync(owner, ct);
        await ParkingDatabase.MigrateMonolithicAsync(owner, ct);
        return new NpgsqlConnectionStringBuilder(AppConnectionString) { Database = name }.ConnectionString;
    }

    public string OwnerConnectionStringFor(string database) =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = database }.ConnectionString;

    /// <summary>Scenario B2: from now on, committing a payment of this session fails (test database only).</summary>
    // Test-only schema, never in a migration (guide F2, step 10). The constraint trigger is deferred:
    // it fires at COMMIT, after every statement of the transaction, whatever order EF Core used.
    // SECURITY DEFINER so that parking_app needs no privilege on test_support.
    internal static async Task InstallFaultInjectionAsync(NpgsqlDataSource owner, CancellationToken ct)
    {
        await using var command = owner.CreateCommand(
            """
            CREATE SCHEMA test_support;
            CREATE TABLE test_support.failing_payment_sessions (session_id uuid PRIMARY KEY);

            CREATE FUNCTION test_support.fail_listed_payment() RETURNS trigger
            LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $$
            BEGIN
                IF EXISTS (SELECT FROM test_support.failing_payment_sessions WHERE session_id = NEW.session_id) THEN
                    RAISE EXCEPTION 'B2 fault injection: payment of session % fails at commit', NEW.session_id;
                END IF;
                RETURN NULL;
            END;
            $$;

            CREATE CONSTRAINT TRIGGER trg_test_fail_payment
                AFTER INSERT ON core.payments
                DEFERRABLE INITIALLY DEFERRED
                FOR EACH ROW EXECUTE FUNCTION test_support.fail_listed_payment();
            """);
        await command.ExecuteNonQueryAsync(ct);
    }

    public Task FailPaymentsOfAsync(Guid sessionId, CancellationToken ct) => FailPaymentsOfAsync(DataSource, sessionId, ct);

    public Task StopFailingPaymentsOfAsync(Guid sessionId, CancellationToken ct) => StopFailingPaymentsOfAsync(DataSource, sessionId, ct);

    internal static async Task FailPaymentsOfAsync(NpgsqlDataSource owner, Guid sessionId, CancellationToken ct)
    {
        await using var command = owner.CreateCommand("INSERT INTO test_support.failing_payment_sessions (session_id) VALUES ($1)");
        command.Parameters.AddWithValue(sessionId);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal static async Task StopFailingPaymentsOfAsync(NpgsqlDataSource owner, Guid sessionId, CancellationToken ct)
    {
        await using var command = owner.CreateCommand("DELETE FROM test_support.failing_payment_sessions WHERE session_id = $1");
        command.Parameters.AddWithValue(sessionId);
        await command.ExecuteNonQueryAsync(ct);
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
