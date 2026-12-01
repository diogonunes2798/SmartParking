using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// The domain projection tests' own PostgreSQL database: the reconciler deletes delivered outbox
/// rows and the publisher marks every pending one, so sharing the assembly database would break
/// the tests that read the outbox rows they caused (same reason as <c>OutboxDatabase</c>).
/// </summary>
public sealed class DomainDatabase(PostgresFixture postgres) : IAsyncLifetime
{
    public const string Name = "domain_projection_tests";

    public string AppConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync() =>
        AppConnectionString = await postgres.CreateMigratedDatabaseAsync(Name, CancellationToken.None);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
