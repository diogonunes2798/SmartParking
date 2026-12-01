using Microsoft.EntityFrameworkCore;
using Parking.Infrastructure.Postgres.Persistence;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Postgres;

/// <summary>
/// The schema of spec section 6.1 after the migrations run on a fresh database: schemas,
/// extensions, tables and the named constraints the application maps to error codes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MigrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Migrate_FreshDatabase_CreatesSchemas()
    {
        var schemas = await ListAsync("SELECT nspname FROM pg_namespace WHERE nspname IN ('core', 'audit', 'messaging')");

        Assert.Equal(["audit", "core", "messaging"], schemas.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Migrate_FreshDatabase_InstallsPostGisAndBtreeGist()
    {
        var extensions = await ListAsync("SELECT extname FROM pg_extension WHERE extname IN ('postgis', 'btree_gist')");

        Assert.Equal(["btree_gist", "postgis"], extensions.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Migrate_FreshDatabase_CreatesTables()
    {
        var tables = await ListAsync(
            "SELECT schemaname || '.' || tablename FROM pg_tables WHERE schemaname IN ('core', 'audit', 'messaging')");

        string[] expected =
        [
            "audit.entries",
            "core.parks", "core.payment_methods", "core.payments", "core.sensors", "core.sessions",
            "core.slots", "core.tariffs", "core.users", "core.vehicles",
            "messaging.inbox", "messaging.outbox",
        ];
        Assert.Equal(expected, tables.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("core", "uq_sessions_open_slot", "status")]
    [InlineData("core", "uq_sessions_open_vehicle", "status")]
    [InlineData("core", "uq_sensors_active_slot", "status")]
    public async Task Migrate_FreshDatabase_CreatesPartialUniqueIndex(string schema, string index, string predicateColumn)
    {
        var (isUnique, predicate) = await IndexAsync(schema, index);

        Assert.True(isUnique);
        Assert.Contains(predicateColumn, predicate, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("core", "uq_slots_park_code")]
    [InlineData("core", "uq_payments_session")]
    public async Task Migrate_FreshDatabase_CreatesUniqueIndex(string schema, string index)
    {
        var (isUnique, predicate) = await IndexAsync(schema, index);

        Assert.True(isUnique);
        Assert.Null(predicate);
    }

    [Fact]
    public async Task Migrate_FreshDatabase_IndexesOnlyUnpublishedOutboxMessages()
    {
        var (isUnique, predicate) = await IndexAsync("messaging", "ix_outbox_unpublished");

        Assert.False(isUnique);
        Assert.Contains("published_at IS NULL", predicate, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrate_FreshDatabase_ExcludesOverlappingTariffsPerZone()
    {
        var definition = await ScalarAsync(
            """
            SELECT pg_get_constraintdef(c.oid) FROM pg_constraint c
            WHERE c.conname = 'ex_tariffs_zone_period' AND c.contype = 'x'
              AND c.conrelid = 'core.tariffs'::regclass
            """);

        Assert.NotNull(definition);
        Assert.Contains("gist", definition, StringComparison.Ordinal);
        Assert.Contains("zone_id WITH =", definition, StringComparison.Ordinal);
        Assert.Contains("WITH &&", definition, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Migrate_FreshDatabase_GeneratesParkLocationAsGeography()
    {
        var column = await ScalarAsync(
            """
            SELECT format_type(a.atttypid, a.atttypmod) || ' ' || a.attgenerated::text
            FROM pg_attribute a
            WHERE a.attrelid = 'core.parks'::regclass AND a.attname = 'location' AND NOT a.attisdropped
            """);
        var indexMethod = await ScalarAsync(
            """
            SELECT am.amname FROM pg_class i JOIN pg_am am ON am.oid = i.relam
            WHERE i.oid = 'core.ix_parks_location'::regclass
            """);

        Assert.Equal("geography(Point,4326) s", column);
        Assert.Equal("gist", indexMethod);
    }

    [Fact]
    public async Task Migrate_FreshDatabase_KeysInboxByConsumerAndMessage()
    {
        var definition = await ScalarAsync(
            """
            SELECT pg_get_constraintdef(c.oid) FROM pg_constraint c
            WHERE c.conname = 'pk_inbox' AND c.contype = 'p' AND c.conrelid = 'messaging.inbox'::regclass
            """);

        Assert.Equal("PRIMARY KEY (consumer, message_id)", definition);
    }

    [Fact]
    public void Model_AfterLastMigration_HasNoPendingChanges()
    {
        using var context = new ParkingDbContextFactory().CreateDbContext([]);

        Assert.False(context.Database.HasPendingModelChanges());
    }

    private async Task<List<string>> ListAsync(string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = fixture.DataSource.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync(ct);

        var values = new List<string>();
        while (await reader.ReadAsync(ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private async Task<string?> ScalarAsync(string sql)
    {
        // A missing relation in a ::regclass cast is an error, not NULL; report it as absent.
        try
        {
            await using var command = fixture.DataSource.CreateCommand(sql);
            return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) as string;
        }
        catch (Npgsql.PostgresException exception) when (exception.SqlState is "42P01" or "3F000")
        {
            return null;
        }
    }

    private async Task<(bool IsUnique, string? Predicate)> IndexAsync(string schema, string index)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var command = fixture.DataSource.CreateCommand(
            """
            SELECT x.indisunique, pg_get_expr(x.indpred, x.indrelid)
            FROM pg_index x
            JOIN pg_class i ON i.oid = x.indexrelid
            JOIN pg_namespace n ON n.oid = i.relnamespace
            WHERE n.nspname = $1 AND i.relname = $2
            """);
        command.Parameters.AddWithValue(schema);
        command.Parameters.AddWithValue(index);
        await using var reader = await command.ExecuteReaderAsync(ct);

        Assert.True(await reader.ReadAsync(ct), $"Index {schema}.{index} does not exist.");
        return (reader.GetBoolean(0), await reader.IsDBNullAsync(1, ct) ? null : reader.GetString(1));
    }
}
