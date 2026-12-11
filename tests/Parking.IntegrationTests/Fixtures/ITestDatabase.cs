using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Parking.IntegrationTests.Fixtures;

/// <summary>
/// The primary store of the variant under test, as the shared scenarios use it: what they arrange or assert
/// beyond the API, in terms every engine can answer.
/// </summary>
public interface ITestDatabase
{
    /// <summary>One unit of work of the variant, like one request.</summary>
    AsyncServiceScope CreateScope();

    /// <summary>Scenario B2: from now on, committing a payment of this session fails.</summary>
    Task FailPaymentsOfAsync(Guid sessionId, CancellationToken ct);

    Task StopFailingPaymentsOfAsync(Guid sessionId, CancellationToken ct);

    /// <summary>"action:EntityType:has-actor" of one entity, oldest first.</summary>
    Task<List<string>> AuditActionsAsync(Guid entityId, CancellationToken ct);

    Task<long> AuditCountAsync(Guid entityId, string action, CancellationToken ct);

    Task<List<string>> OutboxTypesAsync(Guid sessionId, CancellationToken ct);

    Task<JsonElement> OutboxPayloadAsync(Guid sessionId, string type, CancellationToken ct);

    Task<List<(string Type, JsonElement Payload)>> OutboxForAsync(string idProperty, Guid entityId, CancellationToken ct);

    /// <summary>Every row of the outbox, which a variant without a bus leaves empty (Q1).</summary>
    Task<long> OutboxRowsAsync(CancellationToken ct);

    Task<long> PaymentsAsync(Guid sessionId, CancellationToken ct);

    /// <summary>The payments counted in the revenue of one slot.</summary>
    Task<long> RevenuePaymentsAsync(Guid slotId, CancellationToken ct);

    /// <summary>"park|zone|vehicle type|amount" of the revenue of one slot.</summary>
    Task<string?> RevenueOfAsync(Guid slotId, CancellationToken ct);

    /// <summary>A value that changes whenever the stored session is written.</summary>
    Task<string?> SessionTokenAsync(Guid sessionId, CancellationToken ct);

    /// <summary>"status|ended at|amount" of the stored session.</summary>
    Task<string?> SessionStateAsync(Guid sessionId, CancellationToken ct);

    Task SeedOccupancyAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType,
        decimal occupied, decimal available, int transitions, CancellationToken ct);

    Task SeedRevenueAsync(
        string level, DateTimeOffset period, Guid slot, Guid park, Guid zone, string vehicleType,
        decimal amount, long payments, CancellationToken ct);

    /// <summary>The state of the aggregation: computed from <paramref name="from"/> up to <paramref name="until"/>.</summary>
    Task SeedAggregationStateAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct);
}
