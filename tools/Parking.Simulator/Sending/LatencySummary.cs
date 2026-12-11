namespace Parking.Simulator.Sending;

/// <summary>
/// The latency of the old type's load events (I3): those that started before the change and those that started
/// at or after it, so that a change which slows the stores down shows in the second group. P95 by nearest rank.
/// </summary>
internal sealed record LatencySummary(int BeforeCount, double BeforeP95Ms, int AfterCount, double AfterP95Ms)
{
    public static LatencySummary Of(IEnumerable<(TimeSpan Start, double Milliseconds)> events, TimeSpan changeAt)
    {
        var before = events.Where(e => e.Start < changeAt).Select(e => e.Milliseconds).Order().ToList();
        var after = events.Where(e => e.Start >= changeAt).Select(e => e.Milliseconds).Order().ToList();
        return new LatencySummary(before.Count, P95(before), after.Count, P95(after));
    }

    private static double P95(List<double> sorted) => sorted.Count == 0 ? 0 : sorted[(int)Math.Ceiling(0.95 * sorted.Count) - 1];
}
