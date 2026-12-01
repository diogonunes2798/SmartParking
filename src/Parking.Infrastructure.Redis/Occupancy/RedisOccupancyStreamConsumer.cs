using System.Globalization;
using Microsoft.Extensions.Logging;
using Parking.Application.Projection;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Occupancy;

/// <summary>
/// One consumer of the projectors' group on stream:occupancy (F3-PROJ): the group handling is in
/// <see cref="RedisStreamGroupReader"/>; this class reads the entries written by the ingestion
/// (F3-STREAM). An entry that does not read as an event, or whose payload was trimmed, is reported
/// as malformed.
/// </summary>
internal sealed partial class RedisOccupancyStreamConsumer(
    RedisConnection connection,
    RedisStreamSettings streams,
    ProjectionSettings settings,
    ILogger<RedisOccupancyStreamConsumer> logger) : IOccupancyStreamConsumer
{
    private readonly RedisStreamGroupReader reader = new(
        connection,
        streams.OccupancyStreamKey,
        settings.GroupName,
        string.IsNullOrWhiteSpace(settings.ConsumerName) ? Environment.MachineName : settings.ConsumerName,
        settings.ClaimMinIdle,
        logger);

    public async Task<OccupancyBatch> ReadOwnPendingAsync(int count, CancellationToken cancellationToken) =>
        Parse(await reader.ReadOwnPendingAsync(count, cancellationToken));

    public async Task<OccupancyBatch> ReadNewAsync(int count, CancellationToken cancellationToken) =>
        Parse(await reader.ReadNewAsync(count, cancellationToken));

    public async Task<OccupancyBatch> ClaimIdleAsync(int count, CancellationToken cancellationToken) =>
        Parse(await reader.ClaimIdleAsync(count, cancellationToken));

    public Task AcknowledgeAsync(IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken) =>
        reader.AcknowledgeAsync(messageIds, cancellationToken);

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
}
