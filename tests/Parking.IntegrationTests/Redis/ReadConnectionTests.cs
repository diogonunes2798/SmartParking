using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Parking.Application.Availability;
using Parking.Application.Ingestion;
using Parking.Application.Republishing;
using Parking.Infrastructure.Redis;
using Parking.IntegrationTests.Fixtures;
using StackExchange.Redis;

namespace Parking.IntegrationTests.Redis;

/// <summary>
/// F5-E3-READS: with its own connection asked for, the availability reads do not share one with the
/// writes to the stream. Observed in the server, in the last command of each client; a container of
/// its own, so no other test's clients are listed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReadConnectionTests(PausableRedisFixture redis) : IClassFixture<PausableRedisFixture>
{
    private static readonly string[] Reads = ["exists", "hgetall"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_SeparateConnectionAsked_GoThroughAClientThatDoesNotWrite()
    {
        var (readers, writers) = await ClientsAfterAPublishAndAReadAsync(separateReads: true);

        Assert.Single(writers);
        Assert.Single(readers);
        Assert.NotEqual(writers[0], readers[0]);
    }

    [Fact]
    public async Task Reads_SeparateConnectionNotAsked_ShareTheClientThatWrites()
    {
        var (readers, writers) = await ClientsAfterAPublishAndAReadAsync(separateReads: false);

        Assert.Single(writers);
        Assert.Empty(readers);
    }

    // The ids of the clients whose last command was a read of availability, and of those whose last was XADD. The read
    // comes first, so on one shared connection the publish that follows leaves no client with a read as its last command.
    private async Task<(long[] Readers, long[] Writers)> ClientsAfterAPublishAndAReadAsync(bool separateReads)
    {
        await using var admin = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString + ",allowAdmin=true");
        var server = admin.GetServers()[0];
        var before = (await server.ClientListAsync()).Select(client => client.Id).ToHashSet();

        var services = new ServiceCollection().AddLogging().AddMetrics().AddSingleton(TimeProvider.System);
        services.AddRedisInfrastructure(redis.ConnectionString, "ready", TimeSpan.FromSeconds(5), separateReads: separateReads);
        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>())
        {
            await hosted.StartAsync(Ct);
        }

        var parkId = Guid.CreateVersion7();
        await provider.GetRequiredService<IAvailabilityReadModel>().GetAsync(new AvailabilityQuery(AvailabilityScope.Park, parkId, null), Ct);
        var now = TimeProvider.System.GetUtcNow();
        Assert.True(await provider.GetRequiredService<IOccupancyStreamPublisher>().TryPublishAsync(
            new OccupancyEvent(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), parkId, Guid.CreateVersion7(), "free", now, now, null, null), Ct));

        var mine = (await server.ClientListAsync()).Where(client => !before.Contains(client.Id)).ToList();
        return (
            [.. mine.Where(client => Reads.Contains(client.LastCommand)).Select(client => client.Id)],
            [.. mine.Where(client => client.LastCommand == "xadd").Select(client => client.Id)]);
    }
}
