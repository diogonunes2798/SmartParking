extern alias migrator;
using migrator::Parking.Migrator;
using Npgsql;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres;

/// <summary>
/// The compose's one-shot migration service (F3 step 12c, decision F2-MIG): it applies the
/// migrations as the owner role and nothing else, so the API and the workers never hold the owner's password.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MigratorTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Run_EmptyDatabase_AppliesTheMigrationsAndIsRepeatable()
    {
        var connection = await EmptyDatabaseAsync();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var first = await MigratorCommand.RunAsync(connection, null, output, error, Ct);
        var second = await MigratorCommand.RunAsync(connection, null, output, error, Ct);

        Assert.Equal(0, first);
        Assert.Equal(0, second);
        Assert.Empty(error.ToString());
        await using var dataSource = NpgsqlDataSource.Create(connection);
        await using var command = dataSource.CreateCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'messaging' AND table_name IN ('outbox', 'inbox')");
        Assert.Equal(2L, await command.ExecuteScalarAsync(Ct));
    }

    [Theory]
    [InlineData("H", 0L)]
    [InlineData(null, 0L)]
    [InlineData("VPG", 3L)]
    public async Task Run_Variant_CreatesTheTablesOfVpgForThatVariantAlone(string? variant, long tables)
    {
        var connection = await EmptyDatabaseAsync();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await MigratorCommand.RunAsync(connection, variant, output, error, Ct);

        Assert.Equal(0, exit);
        await using var dataSource = NpgsqlDataSource.Create(connection);
        await using var command = dataSource.CreateCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'ingest' AND table_name <> '__ef_migrations_history'");
        Assert.Equal(tables, await command.ExecuteScalarAsync(Ct));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Run_WithoutConnectionString_FailsWithExitCode2(string? connection)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await MigratorCommand.RunAsync(connection, null, output, error, Ct);

        Assert.Equal(2, exit);
        Assert.Contains("ConnectionStrings__Postgres", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_UnreachableDatabase_FailsWithExitCode1AndNoStackTrace()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await MigratorCommand.RunAsync("Host=127.0.0.1;Port=1;Database=parking;Username=postgres;Password=x;Timeout=2", null, output, error, Ct);

        Assert.Equal(1, exit);
        Assert.DoesNotContain("   at ", error.ToString(), StringComparison.Ordinal);
    }

    private async Task<string> EmptyDatabaseAsync()
    {
        var name = $"migrator_{Guid.CreateVersion7():N}";
        await using var command = postgres.DataSource.CreateCommand($"CREATE DATABASE {name}");
        await command.ExecuteNonQueryAsync(Ct);
        return postgres.OwnerConnectionStringFor(name);
    }
}
