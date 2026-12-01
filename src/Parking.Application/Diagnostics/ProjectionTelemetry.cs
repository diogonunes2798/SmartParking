using System.Diagnostics;
using Parking.Application.Projection;

namespace Parking.Application.Diagnostics;

/// <summary>The span of a projector processing one stream message, a child of the span that published it.</summary>
internal static class ProjectionTelemetry
{
    private static readonly ActivitySource Source = new(TelemetryNames.ProjectionSource);

    /// <summary>
    /// A <see cref="ActivityKind.Consumer"/> span whose parent is the producer's <c>traceparent</c>
    /// carried by the message, so the event is one trace from the request to Redis. Without a
    /// traceparent (tracing was off at ingestion, or the entry is a republish) it starts a trace of its own.
    /// </summary>
    public static Activity? StartProcess(OccupancyStreamMessage message)
    {
        var parent = ActivityContext.TryParse(message.Traceparent, null, out var context) ? context : default;
        var activity = Source.StartActivity("stream:occupancy process", ActivityKind.Consumer, parent);
        activity?.SetTag("messaging.system", "redis");
        activity?.SetTag("messaging.operation.type", "process");
        activity?.SetTag("parking.event_id", message.EventId.ToString());
        return activity;
    }
}
