using Npgsql;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres;

/// <summary>
/// Scenario L2, append-only audit (spec section 6.1): a trigger rejects UPDATE, DELETE and
/// TRUNCATE on audit.entries even for the owner, and the application role has no privilege
/// to attempt them or to switch the trigger off.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Scenario", "L2")]
public sealed class AuditAppendOnlyTests(PostgresFixture fixture) : IAsyncDisposable
{
    private const string InsufficientPrivilege = "42501";

    private readonly NpgsqlDataSource app = NpgsqlDataSource.Create(fixture.AppConnectionString);

    [Theory]
    [InlineData("UPDATE audit.entries SET action = 'tampered' WHERE id = $1")]
    [InlineData("DELETE FROM audit.entries WHERE id = $1")]
    public async Task Change_AsOwner_IsRejectedByTrigger(string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await InsertEntryAsync(fixture.DataSource, ct);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(fixture.DataSource, sql, id, ct));

        Assert.Equal(PostgresErrorCodes.RaiseException, exception.SqlState);
        Assert.Contains("append-only", exception.MessageText, StringComparison.Ordinal);
        Assert.Equal("created", await ActionOfAsync(id, ct));
    }

    [Fact]
    public async Task Truncate_AsOwner_IsRejectedByTrigger()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await InsertEntryAsync(fixture.DataSource, ct);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(fixture.DataSource, "TRUNCATE audit.entries", null, ct));

        Assert.Equal(PostgresErrorCodes.RaiseException, exception.SqlState);
        Assert.Equal("created", await ActionOfAsync(id, ct));
    }

    [Theory]
    [InlineData("UPDATE audit.entries SET action = 'tampered' WHERE id = $1")]
    [InlineData("DELETE FROM audit.entries WHERE id = $1")]
    [InlineData("TRUNCATE audit.entries")]
    [InlineData("ALTER TABLE audit.entries DISABLE TRIGGER USER")]
    public async Task Change_AsApplication_IsDeniedPermission(string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await InsertEntryAsync(app, ct);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteAsync(app, sql, sql.Contains("$1", StringComparison.Ordinal) ? id : null, ct));

        Assert.Equal(InsufficientPrivilege, exception.SqlState);
        Assert.Equal("created", await ActionOfAsync(id, ct));
    }

    [Fact]
    public async Task InsertAndSelect_AsApplication_Succeed()
    {
        var ct = TestContext.Current.CancellationToken;

        var id = await InsertEntryAsync(app, ct);

        await using var command = app.CreateCommand("SELECT action FROM audit.entries WHERE id = $1");
        command.Parameters.AddWithValue(id);
        Assert.Equal("created", await command.ExecuteScalarAsync(ct));
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();

    private static async Task<Guid> InsertEntryAsync(NpgsqlDataSource dataSource, CancellationToken ct)
    {
        var id = Guid.CreateVersion7();
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO audit.entries (id, occurred_at, actor_id, action, entity_type, entity_id, data)
            VALUES ($1, now(), NULL, 'created', 'Park', $2, '{}'::jsonb)
            """);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(Guid.CreateVersion7());
        await command.ExecuteNonQueryAsync(ct);
        return id;
    }

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql, Guid? id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(sql);
        if (id is { } value)
        {
            command.Parameters.AddWithValue(value);
        }

        await command.ExecuteNonQueryAsync(ct);
    }

    private async Task<string?> ActionOfAsync(Guid id, CancellationToken ct)
    {
        await using var command = fixture.DataSource.CreateCommand("SELECT action FROM audit.entries WHERE id = $1");
        command.Parameters.AddWithValue(id);
        return await command.ExecuteScalarAsync(ct) as string;
    }
}
