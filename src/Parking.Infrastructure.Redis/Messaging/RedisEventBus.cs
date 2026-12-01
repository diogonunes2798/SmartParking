using System.Globalization;
using Microsoft.Extensions.Logging;
using Parking.Application.Messaging;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Messaging;

/// <summary>
/// <c>XADD stream:domain MAXLEN ~ N</c> with the outbox id as <c>messageId</c> (spec section 7.2).
/// Redis errors (unreachable, timeout, or a server error such as OOM under noeviction) leave the
/// message pending; cancellation propagates so the lease rolls back without counting an attempt.
/// </summary>
internal sealed partial class RedisEventBus(RedisConnection connection, RedisStreamSettings settings, ILogger<RedisEventBus> logger)
    : IEventBus
{
    public async Task<bool> TryPublishAsync(OutboxEnvelope message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        NameValueEntry[] fields =
        [
            new("messageId", message.Id.ToString()),
            new("type", message.Type),
            new("payload", message.Payload),
            new("occurredAt", message.OccurredAt.ToString("O", CultureInfo.InvariantCulture)),
        ];

        try
        {
            var multiplexer = await connection.GetAsync(cancellationToken);
            // StackExchange.Redis takes no token; WaitAsync stops waiting on cancellation.
            await multiplexer.GetDatabase()
                .StreamAddAsync(settings.DomainStreamKey, fields, messageId: null, maxLength: settings.DomainStreamMaxLength, useApproximateMaxLength: true)
                .WaitAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            LogPublishFailed(logger, message.Id, message.Type, exception);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox message {MessageId} ({Type}) was not published; it stays pending")]
    private static partial void LogPublishFailed(ILogger logger, Guid messageId, string type, Exception exception);
}
