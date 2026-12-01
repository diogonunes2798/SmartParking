using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Parking.Application.Ingestion;
using Parking.Application.Republishing;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Ingestion;

/// <summary>
/// Adds an event to stream:occupancy (spec section 7.1, step 3; F3-STREAM), for the ingestion and
/// for the republisher. The entry carries ids, type, <c>occurredAt</c> and <c>receivedAt</c> in Unix
/// milliseconds (the Lua script compares integers; F3-ING) and the <c>traceparent</c> of a producer
/// span, when tracing is on. The whole publish is bounded by
/// <see cref="RedisStreamSettings.OccupancyPublishTimeout"/>: StackExchange.Redis has no per-command
/// timeout, and a paused Redis would otherwise hold the caller for the connection's async timeout.
/// A failure or a timeout returns false; the event stays <c>pending</c>.
/// </summary>
internal sealed partial class RedisOccupancyStreamPublisher(
    RedisConnection connection,
    RedisStreamSettings settings,
    ILogger<RedisOccupancyStreamPublisher> logger) : IOccupancyStreamPublisher
{
    public async Task<bool> TryPublishAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        using var activity = IngestionTelemetry.Source.StartActivity("stream:occupancy publish", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "redis");
        activity?.SetTag("messaging.destination.name", settings.OccupancyStreamKey);
        activity?.SetTag("parking.event_id", occupancyEvent.EventId.ToString());

        List<NameValueEntry> fields =
        [
            new("eventId", occupancyEvent.EventId.ToString()),
            new("slotId", occupancyEvent.SlotId.ToString()),
            new("type", occupancyEvent.Type),
            new("occurredAt", occupancyEvent.OccurredAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)),
            new("receivedAt", occupancyEvent.ReceivedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)),
        ];
        if (activity?.Id is { } traceparent)
        {
            fields.Add(new("traceparent", traceparent));
        }

        try
        {
            await PublishAsync([.. fields], cancellationToken).WaitAsync(settings.OccupancyPublishTimeout, cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            // TimeoutException also covers WaitAsync giving up; the XADD may still land later,
            // which only causes a duplicate delivery that the Lua script ignores.
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            LogPublishFailed(logger, occupancyEvent.EventId, exception);
            return false;
        }
    }

    private async Task PublishAsync(NameValueEntry[] fields, CancellationToken cancellationToken)
    {
        var multiplexer = await connection.GetAsync(cancellationToken);
        await multiplexer.GetDatabase().StreamAddAsync(
            settings.OccupancyStreamKey, fields, messageId: null, maxLength: settings.OccupancyStreamMaxLength, useApproximateMaxLength: true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was not added to the stream; it stays pending for the republisher")]
    private static partial void LogPublishFailed(ILogger logger, Guid eventId, Exception exception);
}
