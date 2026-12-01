using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Parking.Application.Ingestion;
using StackExchange.Redis;

namespace Parking.Infrastructure.Redis.Ingestion;

/// <summary>
/// Variant H, spec section 7.1 step 3: after the inner store accepts an event (MongoDB first),
/// adds it to stream:occupancy. Only accepted events are published; a duplicate is not (Q8).
/// A Redis failure or a publish slower than <see cref="RedisStreamSettings.OccupancyPublishTimeout"/>
/// does not undo the acceptance: the event keeps <c>pending</c> and the republisher sends it
/// (failure case 6). The entry carries what the projection needs: ids, type, <c>occurredAt</c> and
/// <c>receivedAt</c> in Unix milliseconds (the Lua script compares integers; F3-ING) and the
/// <c>traceparent</c> of the producer span, when tracing is on.
/// </summary>
internal sealed partial class StreamPublishingOccupancyEventStore(
    IOccupancyEventStore inner,
    RedisConnection connection,
    RedisStreamSettings settings,
    ILogger<StreamPublishingOccupancyEventStore> logger) : IOccupancyEventStore
{
    public async Task<AppendOutcome> AppendAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(occupancyEvent);

        var outcome = await inner.AppendAsync(occupancyEvent, cancellationToken);
        if (outcome == AppendOutcome.Accepted)
        {
            await TryPublishAsync(occupancyEvent, cancellationToken);
        }

        return outcome;
    }

    private async Task TryPublishAsync(OccupancyEvent occupancyEvent, CancellationToken cancellationToken)
    {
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
        }
        catch (Exception exception) when (exception is RedisException or TimeoutException)
        {
            // TimeoutException also covers WaitAsync giving up; the XADD may still land later,
            // which only causes a duplicate delivery that the Lua script ignores.
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            LogPublishFailed(logger, occupancyEvent.EventId, exception);
        }
    }

    private async Task PublishAsync(NameValueEntry[] fields, CancellationToken cancellationToken)
    {
        var multiplexer = await connection.GetAsync(cancellationToken);
        await multiplexer.GetDatabase().StreamAddAsync(
            settings.OccupancyStreamKey, fields, messageId: null, maxLength: settings.OccupancyStreamMaxLength, useApproximateMaxLength: true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Occupancy event {EventId} was accepted but not published; it stays pending for the republisher")]
    private static partial void LogPublishFailed(ILogger logger, Guid eventId, Exception exception);
}
