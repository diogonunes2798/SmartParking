using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Analytics;

/// <summary>Variant V-PG: the events are rows, deleted once archived and verified (decision 45a).</summary>
internal sealed class PostgresLifecycleWorld : LifecycleWorld
{
    private NpgsqlDataSource owner = null!;

    public static async Task<PostgresLifecycleWorld> CreateAsync(
        PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, int slots, bool enabled, Action<IServiceCollection>? configure)
    {
        var world = new PostgresLifecycleWorld();
        var aggregation = await AggregationWorld.CreateAsync(
            postgres, mongo, redis, Now, settings: world.Settings(enabled), configure: configure, variant: "VPG");
        // The application role may not change a stored event; only the test does.
        world.owner = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(postgres.OwnerConnectionStringFor(aggregation.MongoDatabase)) { MaxPoolSize = 2 }.ConnectionString);
        await world.StartAsync(aggregation, slots);
        return world;
    }

    public override Task ProjectAllAsync() => Task.CompletedTask;

    public override async Task<List<Guid>> ExpiringAsync()
    {
        var stored = await StoredIdsAsync();
        return [.. Appended.Where(id => !stored.Contains(id))];
    }

    public override async Task<bool> IsKeptAsync(Guid id) => (await StoredIdsAsync()).Contains(id);

    public override Task ExpireNowAsync() => Task.CompletedTask;

    public override async Task SetReceivedAtAsync(Guid id, DateTimeOffset receivedAt)
    {
        await using var command = owner.CreateCommand("UPDATE ingest.occupancy_events SET received_at = $1 WHERE event_id = $2");
        command.Parameters.AddWithValue(receivedAt.UtcDateTime);
        command.Parameters.AddWithValue(id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    public override async Task AssertExpiringOnlyIfArchivedAsync()
    {
        var archived = new HashSet<Guid>();
        foreach (var line in await VerifiedLinesAsync())
        {
            using var document = JsonDocument.Parse(line);
            archived.Add(document.RootElement.GetProperty("eventId").GetGuid());
        }

        foreach (var id in await ExpiringAsync())
        {
            Assert.True(archived.Contains(id), $"Event {id} was deleted without being in a verified file.");
        }
    }

    private async Task<HashSet<Guid>> StoredIdsAsync()
    {
        await using var command = owner.CreateCommand("SELECT event_id FROM ingest.occupancy_events");
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var ids = new HashSet<Guid>();
        while (await reader.ReadAsync(Ct))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }
}
