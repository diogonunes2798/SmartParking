using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Ingestion;
using Parking.Infrastructure.Postgres;
using Parking.IntegrationTests.Fixtures;
using Testcontainers.PostgreSql;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// V-PG: an event is accepted, or answered as a duplicate, only once the synchronous replica has confirmed it,
/// as variant H answers only after a majority. When the wait for the replica is cancelled (here by the
/// command's timeout), PostgreSQL commits locally and reports success with a warning: that is not
/// confirmation. A server of its own, told to wait for a standby that does not exist.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresUnconfirmedCommitTests : IAsyncLifetime
{
    // Testcontainers starts PostgreSQL with synchronous_commit off, under which no commit waits for anyone.
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder(TestImages.PostgreSql)
        .WithDatabase("parking")
        .WithCommand("-c", "synchronous_commit=on")
        .Build();

    private NpgsqlDataSource owner = null!;
    private ServiceProvider services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IOccupancyEventStore Store => services.GetRequiredService<IOccupancyEventStore>();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        owner = NpgsqlDataSource.Create(container.GetConnectionString());
        var password = Guid.NewGuid().ToString("n");
        await ExecuteAsync($"CREATE ROLE parking_app_rw NOLOGIN; CREATE ROLE parking_app WITH LOGIN PASSWORD '{password}'; GRANT parking_app_rw TO parking_app;");
        await ParkingDatabase.MigrateAsync(container.GetConnectionString(), CancellationToken.None);
        await ParkingDatabase.MigrateMonolithicAsync(container.GetConnectionString(), CancellationToken.None);
        var application = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Username = "parking_app", Password = password }.ConnectionString;
        services = new ServiceCollection()
            .AddLogging()
            .AddPostgresInfrastructure(application, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddPostgresMonolithicIngestion()
            .BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        await owner.DisposeAsync();
        await container.DisposeAsync();
    }

    [Fact]
    [Trait("Scenario", "A2")]
    public async Task AppendAsync_ReplicaNotConfirming_IsUnavailableUntilItConfirms()
    {
        var stored = new OccupancyEvent(
            Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "free",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "magnetic-v1", null);
        await RequireStandbyAsync("missing");

        var first = await Store.AppendAsync(stored, Ct);
        var retry = await Store.AppendAsync(stored, Ct);
        await RequireStandbyAsync(string.Empty);
        var confirmed = await Store.AppendAsync(stored, Ct);

        Assert.Equal((AppendOutcome.Unavailable, AppendOutcome.Unavailable, AppendOutcome.Duplicate), (first, retry, confirmed));
    }

    private async Task RequireStandbyAsync(string name)
    {
        await ExecuteAsync($"ALTER SYSTEM SET synchronous_standby_names = '{name}'");
        await ExecuteAsync("SELECT pg_reload_conf()");
        // The processes take the new setting on their own time after the signal.
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
