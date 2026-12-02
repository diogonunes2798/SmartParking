using System.Diagnostics.Metrics;

namespace Parking.Application.Diagnostics;

/// <summary>Counters of the aggregation and the lifecycle (F4-D1, F4-LIFE).</summary>
public sealed class AnalyticsMetrics
{
    public const string LateBeforeArchiveName = "parking.aggregation.late_before_archive";
    public const string ArchivedName = "parking.lifecycle.archived";

    private readonly Counter<long> lateBeforeArchive;
    private readonly Counter<long> archived;

    public AnalyticsMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);

        var meter = meterFactory.Create(TelemetryNames.Meter);
        lateBeforeArchive = meter.CreateCounter<long>(
            LateBeforeArchiveName, unit: "{event}", description: "Events that arrived for hours already archived (not recomputed).");
        archived = meter.CreateCounter<long>(ArchivedName, unit: "{event}", description: "Events set to expire after being archived.");
    }

    public void RecordLateBeforeArchive(long events) => lateBeforeArchive.Add(events);

    public void RecordArchived(long events) => archived.Add(events);
}
