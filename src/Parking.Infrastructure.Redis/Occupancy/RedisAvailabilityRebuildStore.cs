using Parking.Application.Analytics;
using Parking.Application.DomainProjection;
using Parking.Application.Projection;
using Parking.Application.Rebuild;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// The rebuild's writes (F4-REBUILD), through the same <c>occupancy.lua</c> operations as the
/// projectors, sent in pipelined groups. The ready marker is set by a script that first checks the
/// token, so a Redis lost while the rebuild ran is never marked ready.
/// </summary>
internal sealed class RedisAvailabilityRebuildStore(
    RedisConnection connection,
    RedisStreamSettings streams,
    ProjectionSettings projection,
    RedisAvailabilitySettings settings) : IAvailabilityRebuildStore
{
    private const int PipelineSize = 500;

    private const string CompleteScript =
        """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then
          return 0
        end
        redis.call('SET', KEYS[2], '1')
        redis.call('DEL', KEYS[1])
        return 1
        """;

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken) =>
        await (await DatabaseAsync(cancellationToken)).KeyExistsAsync(settings.ReadyKey).WaitAsync(cancellationToken);

    public async Task BeginAsync(string token, CancellationToken cancellationToken) =>
        await (await DatabaseAsync(cancellationToken)).StringSetAsync(settings.RebuildKey, token).WaitAsync(cancellationToken);

    public async Task EnsureConsumerGroupsAsync(CancellationToken cancellationToken)
    {
        var db = await DatabaseAsync(cancellationToken);
        foreach (var (stream, group) in new[]
        {
            (streams.OccupancyStreamKey, projection.GroupName),
            (streams.DomainStreamKey, ConfigurationProjector.ConsumerName),
            (streams.DomainStreamKey, RevenueProjector.ConsumerName),
        })
        {
            try
            {
                await db.StreamCreateConsumerGroupAsync(stream, group, "0", createStream: true).WaitAsync(cancellationToken);
            }
            catch (RedisServerException exception) when (exception.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal))
            {
                // The group already exists.
            }
        }
    }

    public Task ApplyParksAsync(IReadOnlyCollection<ParkSnapshot> parks, CancellationToken cancellationToken) =>
        PipelineAsync(
            parks,
            (db, park) => OccupancyScript.ApplyParkAsync(
                db,
                new ParkConfiguration(
                    park.ParkId, park.Version, park.ZoneId, park.OperatorId, park.Name, park.Capacity, park.Type, park.Latitude, park.Longitude),
                cancellationToken),
            cancellationToken);

    public Task ApplySlotsAsync(IReadOnlyCollection<SlotSnapshot> slots, CancellationToken cancellationToken) =>
        PipelineAsync(
            slots,
            (db, slot) => OccupancyScript.ApplySlotAsync(
                db, new SlotConfiguration(slot.SlotId, slot.Version, slot.ParkId, slot.VehicleType, slot.IsActive), cancellationToken),
            cancellationToken);

    public Task ApplyEventsAsync(IReadOnlyCollection<SlotStateEvent> events, CancellationToken cancellationToken) =>
        PipelineAsync(
            events,
            (db, latest) => OccupancyScript.ApplyEventAsync(
                db,
                new OccupancyChange(latest.SlotId, latest.EventId, latest.Occupied ? "occupied" : "free", latest.OccurredAt.ToUnixTimeMilliseconds()),
                cancellationToken),
            cancellationToken);

    public async Task<bool> TryCompleteAsync(string token, CancellationToken cancellationToken)
    {
        var db = await DatabaseAsync(cancellationToken);
        var reply = await db.ScriptEvaluateAsync(CompleteScript, [settings.RebuildKey, settings.ReadyKey], [token]).WaitAsync(cancellationToken);
        return (int)reply == 1;
    }

    private async Task PipelineAsync<T>(IReadOnlyCollection<T> items, Func<IDatabase, T, Task> apply, CancellationToken cancellationToken)
    {
        var db = await DatabaseAsync(cancellationToken);
        foreach (var chunk in items.Chunk(PipelineSize))
        {
            await Task.WhenAll(chunk.Select(item => apply(db, item)));
        }
    }

    private async Task<IDatabase> DatabaseAsync(CancellationToken cancellationToken) =>
        (await connection.GetAsync(cancellationToken)).GetDatabase();
}
