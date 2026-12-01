using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Parking.Application.Messaging;
using Parking.Application.Persistence;
using Parking.Infrastructure.Postgres;
using Parking.Infrastructure.Redis;
using Parking.IntegrationTests.Fixtures;
using Parking.IntegrationTests.Postgres.Repositories;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Messaging;

/// <summary>
/// Spec section 7.2, step 2 (guide F2, step 13): the publisher leases unpublished messages with
/// FOR UPDATE SKIP LOCKED, adds them to stream:domain with their outbox id as messageId, and sets
/// published_at only after the stream accepted them. The store connects as parking_app.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OutboxPublisherTests(OutboxDatabase database, RedisFixture redis) : IClassFixture<OutboxDatabase>
{
    private const string UnreachableRedis = "127.0.0.1:1,connectTimeout=500,asyncTimeout=1000,abortConnect=false";

    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero));

    private readonly string stream = $"stream:domain:test:{Guid.CreateVersion7():N}";

    [Fact]
    public async Task PublishPending_PendingMessages_AppearInStreamInOrderAndAreMarkedPublished()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetOutboxAsync(ct);
        await using var services = Services(redis.ConnectionString, batchSize: 10);
        var ids = await EnqueueAsync(services, 3, ct);

        var result = await PublishAsync(services, ct);

        Assert.Equal(new PublishResult(3, 3), result);
        var entries = await redis.Connection.GetDatabase().StreamRangeAsync(stream);
        Assert.Equal(ids, entries.Select(entry => Guid.Parse(entry["messageId"].ToString())));
        Assert.All(entries, entry => Assert.Equal("tests.probe-changed", entry["type"].ToString()));
        Assert.Contains("\"entityId\"", entries[0]["payload"].ToString(), StringComparison.Ordinal);
        Assert.Equal(ids.Select(_ => $"{clock.GetUtcNow():O}|0"), await StateAsync(ids, ct));
    }

    [Fact]
    public async Task PublishPending_SecondPass_PublishesNothingAgain()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetOutboxAsync(ct);
        await using var services = Services(redis.ConnectionString, batchSize: 10);
        await EnqueueAsync(services, 2, ct);
        await PublishAsync(services, ct);

        var second = await PublishAsync(services, ct);

        Assert.Equal(new PublishResult(0, 0), second);
        Assert.Equal(2, await redis.Connection.GetDatabase().StreamLengthAsync(stream));
    }

    [Fact]
    public async Task PublishPending_RedisUnreachable_KeepsMessagesPendingAndCountsOneAttempt()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetOutboxAsync(ct);
        await using var services = Services(UnreachableRedis, batchSize: 10);
        var ids = await EnqueueAsync(services, 2, ct);

        var result = await PublishAsync(services, ct);

        Assert.Equal(new PublishResult(2, 0), result);
        // The pass stops at the first failure: the oldest message counts one attempt, the next none.
        Assert.Equal(["pending|1", "pending|0"], await StateAsync(ids, ct));
    }

    [Fact]
    public async Task PublishPending_Cancelled_RollsBackWithoutCountingAnAttempt()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetOutboxAsync(ct);
        await using var services = Services(redis.ConnectionString, batchSize: 10, bus: new CancelledBus());
        var ids = await EnqueueAsync(services, 1, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PublishAsync(services, ct));

        Assert.Equal(["pending|0"], await StateAsync(ids, ct));
    }

    [Fact]
    public async Task Lease_TwoOpenLeases_HoldDisjointMessages()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetOutboxAsync(ct);
        await using var services = Services(redis.ConnectionString, batchSize: 10);
        var ids = await EnqueueAsync(services, 6, ct);
        await using var scopeA = services.CreateAsyncScope();
        await using var scopeB = services.CreateAsyncScope();

        await using var leaseA = await scopeA.ServiceProvider.GetRequiredService<IOutboxStore>().LeaseAsync(4, ct);
        await using var leaseB = await scopeB.ServiceProvider.GetRequiredService<IOutboxStore>().LeaseAsync(4, ct);

        Assert.Equal(ids[..4], leaseA.Messages.Select(message => message.Id));
        Assert.Equal(ids[4..], leaseB.Messages.Select(message => message.Id));
        foreach (var message in leaseA.Messages.Concat(leaseB.Messages))
        {
            (leaseA.Messages.Contains(message) ? leaseA : leaseB).MarkPublished(message.Id, clock.GetUtcNow());
        }

        await leaseA.CommitAsync(ct);
        await leaseB.CommitAsync(ct);
        Assert.All(await StateAsync(ids, ct), state => Assert.EndsWith("|0", state, StringComparison.Ordinal));
        Assert.DoesNotContain("pending|0", await StateAsync(ids, ct));
    }

    [Fact]
    public async Task PublishPending_TwoPublishersRacing_PublishEachMessageOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetOutboxAsync(ct);
        await using var services = Services(redis.ConnectionString, batchSize: 5);
        var ids = await EnqueueAsync(services, 50, ct);

        await Task.WhenAll(DrainAsync(services, ct), DrainAsync(services, ct));

        var entries = await redis.Connection.GetDatabase().StreamRangeAsync(stream);
        var published = entries.Select(entry => Guid.Parse(entry["messageId"].ToString())).ToList();
        Assert.Equal(published.Count, published.Distinct().Count());
        Assert.Equal(ids.Order(), published.Order());
        Assert.DoesNotContain(await StateAsync(ids, ct), state => state.StartsWith("pending", StringComparison.Ordinal));
    }

    private ServiceProvider Services(string redisConnection, int batchSize, IEventBus? bus = null)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<TimeProvider>(clock)
            .AddSingleton(new RedisStreamSettings { DomainStreamKey = stream })
            .AddSingleton(new OutboxPublisherSettings { BatchSize = batchSize })
            .AddPostgresInfrastructure(database.AppConnectionString, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddRedisInfrastructure(redisConnection, readinessTag: "ready", checkTimeout: TimeSpan.FromSeconds(3))
            .AddScoped<OutboxPublisher>();
        if (bus is not null)
        {
            services.AddSingleton(bus);
        }

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private async Task<List<Guid>> EnqueueAsync(ServiceProvider services, int count, CancellationToken ct)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));   // distinct occurred_at: the publisher's order is observable
            await using var scope = services.CreateAsyncScope();
            var id = Guid.CreateVersion7();
            scope.ServiceProvider.GetRequiredService<IOutbox>().Enqueue(new ProbeChanged(id, clock.GetUtcNow(), Guid.CreateVersion7()));
            Assert.True((await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().CommitAsync(ct)).IsCommitted);
            ids.Add(id);
        }

        return ids;
    }

    private static async Task<PublishResult> PublishAsync(ServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OutboxPublisher>().PublishPendingAsync(ct);
    }

    private static async Task DrainAsync(ServiceProvider services, CancellationToken ct)
    {
        while ((await PublishAsync(services, ct)).Leased > 0)
        {
        }
    }

    private async Task ResetOutboxAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("DELETE FROM messaging.outbox", connection);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>"published_at|attempts" per id, in the given order; "pending" while unpublished.</summary>
    private async Task<List<string>> StateAsync(List<Guid> ids, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync(ct);
        var states = new List<string>();
        foreach (var id in ids)
        {
            await using var command = new NpgsqlCommand(
                "SELECT published_at, attempts FROM messaging.outbox WHERE id = $1", connection)
            { Parameters = { new() { Value = id } } };
            await using var reader = await command.ExecuteReaderAsync(ct);
            Assert.True(await reader.ReadAsync(ct));
            states.Add($"{(reader.IsDBNull(0) ? "pending" : reader.GetFieldValue<DateTimeOffset>(0).ToString("O"))}|{reader.GetInt32(1)}");
        }

        return states;
    }

    /// <summary>A bus whose publish is cancelled, as at shutdown.</summary>
    private sealed class CancelledBus : IEventBus
    {
        public Task<bool> TryPublishAsync(OutboxEnvelope message, CancellationToken cancellationToken) =>
            Task.FromCanceled<bool>(new CancellationToken(canceled: true));
    }
}
