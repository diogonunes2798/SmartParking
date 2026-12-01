using System.Globalization;
using Microsoft.Extensions.Logging;
using Parking.Application.Projection;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// One consumer of the projectors' group on stream:occupancy (F3-PROJ). The group is created
/// with MKSTREAM from id 0, so a group created after events were added still sees them; an
/// existing group (BUSYGROUP) is fine. When Redis answers NOGROUP (the group was lost with the
/// Redis data, H1, or destroyed), the group is recreated and the read repeated once; the
/// rebuild of F5 relies on this. XAUTOCLAIM keeps its cursor between passes; ids it reports as
/// deleted (trimmed by MAXLEN) leave the pending list, and their events stay <c>pending</c> in
/// MongoDB for the republisher (failure case 8). Reads poll: a blocking XREADGROUP on the shared
/// multiplexer would hold up every other command (advisor point 6).
/// </summary>
internal sealed partial class RedisOccupancyStreamConsumer(
    RedisConnection connection,
    RedisStreamSettings streams,
    ProjectionSettings settings,
    ILogger<RedisOccupancyStreamConsumer> logger) : IOccupancyStreamConsumer
{
    private readonly string consumer = string.IsNullOrWhiteSpace(settings.ConsumerName) ? Environment.MachineName : settings.ConsumerName;
    private RedisValue claimCursor = "0-0";
    private bool groupReady;

    public Task<OccupancyBatch> ReadOwnPendingAsync(int count, CancellationToken cancellationToken) =>
        WithGroupAsync(async db => Parse(await db.StreamReadGroupAsync(streams.OccupancyStreamKey, settings.GroupName, consumer, "0", count)), cancellationToken);

    public Task<OccupancyBatch> ReadNewAsync(int count, CancellationToken cancellationToken) =>
        WithGroupAsync(async db => Parse(await db.StreamReadGroupAsync(streams.OccupancyStreamKey, settings.GroupName, consumer, ">", count)), cancellationToken);

    public Task<OccupancyBatch> ClaimIdleAsync(int count, CancellationToken cancellationToken) =>
        WithGroupAsync(
            async db =>
            {
                var claimed = await db.StreamAutoClaimAsync(
                    streams.OccupancyStreamKey, settings.GroupName, consumer, (long)settings.ClaimMinIdle.TotalMilliseconds, claimCursor, count);
                claimCursor = claimed.NextStartId;
                if (claimed.DeletedIds is { Length: > 0 } deleted)
                {
                    LogTrimmedWhilePending(logger, deleted.Length);
                }

                return Parse(claimed.ClaimedEntries ?? []);
            },
            cancellationToken);

    public async Task AcknowledgeAsync(IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (messageIds.Count == 0)
        {
            return;
        }

        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        await db.StreamAcknowledgeAsync(streams.OccupancyStreamKey, settings.GroupName, [.. messageIds.Select(id => (RedisValue)id)])
            .WaitAsync(cancellationToken);
    }

    private async Task<OccupancyBatch> WithGroupAsync(Func<IDatabase, Task<OccupancyBatch>> read, CancellationToken cancellationToken)
    {
        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        if (!groupReady)
        {
            await EnsureGroupAsync(db, cancellationToken);
        }

        try
        {
            return await read(db).WaitAsync(cancellationToken);
        }
        catch (RedisServerException exception) when (exception.Message.StartsWith("NOGROUP", StringComparison.Ordinal))
        {
            LogGroupRecreated(logger, settings.GroupName);
            claimCursor = "0-0";
            await EnsureGroupAsync(db, cancellationToken);
            return await read(db).WaitAsync(cancellationToken);
        }
    }

    private async Task EnsureGroupAsync(IDatabase db, CancellationToken cancellationToken)
    {
        try
        {
            await db.StreamCreateConsumerGroupAsync(streams.OccupancyStreamKey, settings.GroupName, "0", createStream: true).WaitAsync(cancellationToken);
        }
        catch (RedisServerException exception) when (exception.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal))
        {
            // The group already exists.
        }

        groupReady = true;
    }

    private OccupancyBatch Parse(StreamEntry[] entries)
    {
        var messages = new List<OccupancyStreamMessage>(entries.Length);
        var malformed = new List<string>();
        foreach (var entry in entries)
        {
            if (TryParse(entry) is { } message)
            {
                messages.Add(message);
            }
            else
            {
                malformed.Add(entry.Id!);
                LogMalformed(logger, entry.Id!);
            }
        }

        return new OccupancyBatch(messages, malformed);
    }

    /// <summary>The fields written by the ingestion (F3-STREAM); anything else is malformed.</summary>
    private static OccupancyStreamMessage? TryParse(StreamEntry entry)
    {
        if (entry.IsNull || entry.Values is null)
        {
            return null;
        }

        var type = (string?)entry["type"];
        return Guid.TryParse((string?)entry["eventId"], out var eventId)
            && Guid.TryParse((string?)entry["slotId"], out var slotId)
            && type is "occupied" or "free"
            && long.TryParse((string?)entry["occurredAt"], NumberStyles.None, CultureInfo.InvariantCulture, out var occurredAt)
            && long.TryParse((string?)entry["receivedAt"], NumberStyles.None, CultureInfo.InvariantCulture, out var receivedAt)
                ? new OccupancyStreamMessage(entry.Id!, eventId, slotId, type, occurredAt, receivedAt, (string?)entry["traceparent"])
                : null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Malformed occupancy stream entry {MessageId} acknowledged; its event, if stored, stays pending for the republisher")]
    private static partial void LogMalformed(ILogger logger, string messageId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer group {Group} was missing and has been recreated from the start of the stream")]
    private static partial void LogGroupRecreated(ILogger logger, string group);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} pending stream entries were trimmed before they were processed; the republisher covers their events")]
    private static partial void LogTrimmedWhilePending(ILogger logger, int count);
}
