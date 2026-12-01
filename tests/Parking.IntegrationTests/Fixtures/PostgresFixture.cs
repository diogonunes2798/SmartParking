using Npgsql;
using Testcontainers.PostgreSql;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// One PostgreSQL + PostGIS container per test assembly. Single node, no TLS
/// (decision F1-TC): replication and TLS are proved on the compose environment.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder(TestImages.PostgreSql)
        .WithDatabase("parking")
        .Build();

    public NpgsqlDataSource DataSource { get; private set; } = null!;

    public string ConnectionString => container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await container.StartAsync();
        DataSource = NpgsqlDataSource.Create(container.GetConnectionString());
    }

    public async ValueTask DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        await container.DisposeAsync();
    }
}
