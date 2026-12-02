using System.Globalization;
using Microsoft.Extensions.Logging;
using Parking.Application.DomainProjection;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.DomainProjection;

/// <summary>
/// One consumer of one group on stream:domain, one group per projector (F3-DOMAIN, F4-AGG): the group handling is in
/// <see cref="RedisStreamGroupReader"/>; this class reads the entries written by the outbox
/// publisher (<c>messageId</c>, <c>type</c>, <c>payload</c>, <c>occurredAt</c>; F2-PUBLISHER). An
/// entry without a readable envelope is reported as malformed.
/// </summary>
internal sealed partial class RedisDomainStreamConsumer(
    RedisConnection connection,
    RedisStreamSettings streams,
    DomainProjectionSettings settings,
    ILogger<RedisDomainStreamConsumer> logger,
    string group) : IDomainStreamConsumer
{
    private readonly RedisStreamGroupReader reader = new(
        connection,
        streams.DomainStreamKey,
        group,
        string.IsNullOrWhiteSpace(settings.ConsumerName) ? Environment.MachineName : settings.ConsumerName,
        settings.ClaimMinIdle,
        logger);

    public async Task<DomainBatch> ReadOwnPendingAsync(int count, CancellationToken cancellationToken) =>
        Parse(await reader.ReadOwnPendingAsync(count, cancellationToken));

    public async Task<DomainBatch> ReadNewAsync(int count, CancellationToken cancellationToken) =>
        Parse(await reader.ReadNewAsync(count, cancellationToken));

    public async Task<DomainBatch> ClaimIdleAsync(int count, CancellationToken cancellationToken) =>
        Parse(await reader.ClaimIdleAsync(count, cancellationToken));

    public Task AcknowledgeAsync(IReadOnlyCollection<string> entryIds, CancellationToken cancellationToken) =>
        reader.AcknowledgeAsync(entryIds, cancellationToken);

    private DomainBatch Parse(StreamEntry[] entries)
    {
        var messages = new List<DomainStreamMessage>(entries.Length);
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

        return new DomainBatch(messages, malformed);
    }

    private static DomainStreamMessage? TryParse(StreamEntry entry)
    {
        if (entry.IsNull || entry.Values is null)
        {
            return null;
        }

        var type = (string?)entry["type"];
        var payload = (string?)entry["payload"];
        return Guid.TryParse((string?)entry["messageId"], out var messageId)
            && !string.IsNullOrWhiteSpace(type)
            && payload is not null
            && DateTimeOffset.TryParse((string?)entry["occurredAt"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var occurredAt)
                ? new DomainStreamMessage(entry.Id!, messageId, type, payload, occurredAt)
                : null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Malformed domain stream entry {EntryId} acknowledged without an inbox row; the reconciler sends a good copy from the outbox")]
    private static partial void LogMalformed(ILogger logger, string entryId);
}
