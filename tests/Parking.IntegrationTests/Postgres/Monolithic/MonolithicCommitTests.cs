using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.Application.Auditing;
using Parking.Application.Messaging;
using Parking.Application.Persistence;
using Parking.Application.Sessions;
using Parking.Domain.Common;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// V-PG (Q1): there is no bus and no persisted outbox; the revenue of a payment is added in the
/// command's transaction, with the change and the audit entry, and all or none of them commit (B2).
/// </summary>
[Trait("Category", "Integration")]
public sealed class MonolithicCommitTests(MonolithicDatabaseFixture database)
    : IClassFixture<MonolithicDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset PaidAt = new(2026, 12, 11, 10, 30, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await database.ExecuteAsync(
        "TRUNCATE analytics.revenue_hour, analytics.revenue_day, analytics.revenue_week, analytics.revenue_month", Ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    [Trait("Scenario", "B1")]
    public async Task CommitAsync_PaidSession_AddsTheRevenueOfEveryPeriodAndWritesNoOutboxRow()
    {
        var entityId = Guid.CreateVersion7();

        var result = await CommitPaymentAsync(entityId, 2.50m);

        Assert.Equal(CommitResult.Committed, result);
        foreach (var level in new[] { "hour", "day", "week", "month" })
        {
            Assert.Equal(2.50m, await ScalarAsync<decimal>($"SELECT sum(amount) FROM analytics.revenue_{level}"));
        }

        Assert.Equal(1, await ScalarAsync<long>($"SELECT count(*) FROM audit.entries WHERE entity_id = '{entityId}'"));
        Assert.Equal(0, await ScalarAsync<long>("SELECT count(*) FROM messaging.outbox"));
    }

    [Fact]
    [Trait("Scenario", "B2")]
    public async Task CommitAsync_RevenueCannotBeAdded_NeitherTheAuditNorTheRevenueIsKept()
    {
        var entityId = Guid.CreateVersion7();
        await database.ExecuteAsync(
            "ALTER TABLE analytics.revenue_month ADD CONSTRAINT ck_test_refuse CHECK (amount < 100)", Ct);

        try
        {
            // The last level fails, after the audit entry and the other levels were written.
            await Assert.ThrowsAsync<PostgresException>(() => CommitPaymentAsync(entityId, 250m));
        }
        finally
        {
            await database.ExecuteAsync("ALTER TABLE analytics.revenue_month DROP CONSTRAINT ck_test_refuse", Ct);
        }

        Assert.Equal(0, await ScalarAsync<long>("SELECT count(*) FROM analytics.revenue_hour"));
        Assert.Equal(0, await ScalarAsync<long>($"SELECT count(*) FROM audit.entries WHERE entity_id = '{entityId}'"));
    }

    private async Task<CommitResult> CommitPaymentAsync(Guid sessionId, decimal amount)
    {
        await using var scope = database.Services.CreateAsyncScope();
        var paid = new SessionPaid(
            Guid.CreateVersion7(), PaidAt, sessionId, Guid.CreateVersion7(), Guid.CreateVersion7(), amount, PaidAt,
            Guid.CreateVersion7(), Guid.CreateVersion7(), VehicleType.Car);
        scope.ServiceProvider.GetRequiredService<IAuditLog>()
            .Record(new AuditRecord("sessions.pay", "session", sessionId, null, PaidAt, paid));
        scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue(paid);
        return await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(Ct);
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var command = database.Owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
