using System.Globalization;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Projection;

/// <summary>
/// The scripts of a batch go to Redis together (decision F5-PROJ-BATCH). With <c>appendfsync
/// always</c> each iteration of Redis's event loop ends in one fsync, so a projector that waits for
/// each reply before sending the next costs at least one iteration per message.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ProjectorBatchingTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, PausableRedisFixture dedicated)
    : IClassFixture<PausableRedisFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Project_FullBatch_TakesFarFewerEventLoopCyclesThanMessages()
    {
        // A Redis of its own: the cycle counter is the server's, so no other test may use it.
        await using var world = new ProjectionWorld(postgres, mongo, redis, dedicated.ConnectionString, dedicated.Connection);
        await using var admin = await ConnectionMultiplexer.ConnectAsync($"{dedicated.ConnectionString},allowAdmin=true");
        var projector = world.Projector();
        await AddAsync(world, 1);
        await ProjectionWorld.DrainAsync(projector, Ct);
        await AddAsync(world, 100);
        var before = await EventLoopCyclesAsync(admin);

        var result = await projector.ProjectAsync(Ct);

        var cycles = await EventLoopCyclesAsync(admin) - before;
        Assert.Equal(100, result.Applied);
        Assert.True(cycles <= 40, $"{cycles} event loop cycles for 100 messages");
        Assert.Equal(0, await world.PendingInGroupAsync());
    }

    private static async Task AddAsync(ProjectionWorld world, int count)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < count; i++)
        {
            await world.Redis.StreamAddAsync(world.StreamKey,
            [
                new("eventId", Guid.CreateVersion7().ToString()),
                new("slotId", Guid.CreateVersion7().ToString()),
                new("type", "occupied"),
                new("occurredAt", now),
                new("receivedAt", now),
            ]);
        }
    }

    private static async Task<long> EventLoopCyclesAsync(ConnectionMultiplexer admin)
    {
        var info = (string)(await admin.GetDatabase().ExecuteAsync("INFO", "stats"))!;
        var line = info.Split("\r\n").Single(l => l.StartsWith("eventloop_cycles:", StringComparison.Ordinal));
        return long.Parse(line.AsSpan("eventloop_cycles:".Length), CultureInfo.InvariantCulture);
    }
}
