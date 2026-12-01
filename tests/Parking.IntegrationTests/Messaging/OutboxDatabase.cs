using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Messaging;

/// <summary>
/// The publisher tests' own database: publishing marks every pending message, so sharing the
/// assembly database would publish messages other tests expect to find pending.
/// </summary>
public sealed class OutboxDatabase(PostgresFixture postgres) : IAsyncLifetime
{
    public const string Name = "outbox_publisher_tests";

    public string AppConnectionString { get; private set; } = string.Empty;

    public string OwnerConnectionString => postgres.OwnerConnectionStringFor(Name);

    public async ValueTask InitializeAsync() =>
        AppConnectionString = await postgres.CreateMigratedDatabaseAsync(Name, CancellationToken.None);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
