using System.Diagnostics.Metrics;

namespace Parking.Application.Diagnostics;

/// <summary>
/// The consistency window of G1 (spec section 12; RNF-01 "evento recebido até visível"), recorded
/// by the projectors when a change is first applied in Redis: for an occupancy event, from the
/// API's <c>receivedAt</c>; for a configuration change, from the outbox's <c>occurred_at</c>. The
/// histogram is in seconds with bucket boundaries chosen for seconds (the OpenTelemetry defaults
/// assume milliseconds, which would put every value in the first bucket). The meter comes from the
/// host's <see cref="IMeterFactory"/>, so a test can listen to one host only.
/// </summary>
public sealed class ConsistencyMetrics
{
    public const string WindowName = "parking.consistency.window";

    private readonly Histogram<double> window;

    public ConsistencyMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(TelemetryNames.Meter);
        window = meter.CreateHistogram(
            WindowName,
            unit: "s",
            description: "Time from the change being received to its first application in Redis.",
            advice: new InstrumentAdvice<double>
            {
                HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 10, 30],
            });
    }

    public void RecordOccupancy(TimeSpan elapsed) => Record("occupancy", elapsed);

    public void RecordConfiguration(TimeSpan elapsed) => Record("configuration", elapsed);

    /// <summary>A negative value (clocks of two processes disagreeing by a few milliseconds) is recorded as zero.</summary>
    private void Record(string consumer, TimeSpan elapsed) =>
        window.Record(Math.Max(0, elapsed.TotalSeconds), new KeyValuePair<string, object?>("consumer", consumer));
}
