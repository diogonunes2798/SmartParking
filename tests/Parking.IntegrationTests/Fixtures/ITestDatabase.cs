using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>The relational database of the variant under test, as the shared scenarios use it.</summary>
public interface ITestDatabase
{
    /// <summary>The owner role, for assertions on the data.</summary>
    NpgsqlDataSource DataSource { get; }

    /// <summary>One unit of work of the PostgreSQL infrastructure, like one request.</summary>
    AsyncServiceScope CreateScope();

    /// <summary>Scenario B2: from now on, committing a payment of this session fails.</summary>
    Task FailPaymentsOfAsync(Guid sessionId, CancellationToken ct);

    Task StopFailingPaymentsOfAsync(Guid sessionId, CancellationToken ct);
}
