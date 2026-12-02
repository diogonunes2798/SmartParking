using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis;

/// <summary>
/// One consumer of a consumer group on a stream, below the parsing of the entries: the group is
/// created with MKSTREAM from id 0, so a group created after events were added still sees them;
/// an existing group (BUSYGROUP) is fine. When Redis answers NOGROUP (the group was lost with the
/// Redis data, H1, or destroyed), the group is recreated and the read repeated once; the rebuild
/// of the availability state relies on this. XAUTOCLAIM keeps its cursor between passes; ids it reports as deleted
/// (trimmed by MAXLEN) leave the pending list. Reads poll: a blocking XREADGROUP on the shared
/// multiplexer would hold up every other command (F3-PROJ, advisor point 6). Shared by the
/// occupancy projector and the domain event projectors (F3-DOMAIN).
/// </summary>
internal sealed partial class RedisStreamGroupReader(
    RedisConnection connection,
    string stream,
    string group,
    string consumer,
    TimeSpan claimMinIdle,
    ILogger logger)
{
    private RedisValue claimCursor = "0-0";
    private bool groupReady;

    /// <summary>This consumer's delivered but unacknowledged entries (after a restart or a failed pass).</summary>
    public Task<StreamEntry[]> ReadOwnPendingAsync(int count, CancellationToken cancellationToken) =>
        WithGroupAsync(db => db.StreamReadGroupAsync(stream, group, consumer, "0", count), cancellationToken);

    public Task<StreamEntry[]> ReadNewAsync(int count, CancellationToken cancellationToken) =>
        WithGroupAsync(db => db.StreamReadGroupAsync(stream, group, consumer, ">", count), cancellationToken);

    /// <summary>Entries of other consumers idle for longer than the threshold, now this consumer's.</summary>
    public Task<StreamEntry[]> ClaimIdleAsync(int count, CancellationToken cancellationToken) =>
        WithGroupAsync(
            async db =>
            {
                var claimed = await db.StreamAutoClaimAsync(stream, group, consumer, (long)claimMinIdle.TotalMilliseconds, claimCursor, count);
                claimCursor = claimed.NextStartId;
                if (claimed.DeletedIds is { Length: > 0 } deleted)
                {
                    LogTrimmedWhilePending(logger, deleted.Length, stream);
                }

                return claimed.ClaimedEntries ?? [];
            },
            cancellationToken);

    public async Task AcknowledgeAsync(IReadOnlyCollection<string> entryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        if (entryIds.Count == 0)
        {
            return;
        }

        var db = (await connection.GetAsync(cancellationToken)).GetDatabase();
        await db.StreamAcknowledgeAsync(stream, group, [.. entryIds.Select(id => (RedisValue)id)]).WaitAsync(cancellationToken);
    }

    private async Task<StreamEntry[]> WithGroupAsync(Func<IDatabase, Task<StreamEntry[]>> read, CancellationToken cancellationToken)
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
            LogGroupRecreated(logger, group, stream);
            claimCursor = "0-0";
            await EnsureGroupAsync(db, cancellationToken);
            return await read(db).WaitAsync(cancellationToken);
        }
    }

    private async Task EnsureGroupAsync(IDatabase db, CancellationToken cancellationToken)
    {
        try
        {
            await db.StreamCreateConsumerGroupAsync(stream, group, "0", createStream: true).WaitAsync(cancellationToken);
        }
        catch (RedisServerException exception) when (exception.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal))
        {
            // The group already exists.
        }

        groupReady = true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer group {Group} on {Stream} was missing and has been recreated from the start of the stream")]
    private static partial void LogGroupRecreated(ILogger logger, string group, string stream);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Count} pending entries of {Stream} were trimmed before they were processed; the republisher or reconciler covers them")]
    private static partial void LogTrimmedWhilePending(ILogger logger, int count, string stream);
}
