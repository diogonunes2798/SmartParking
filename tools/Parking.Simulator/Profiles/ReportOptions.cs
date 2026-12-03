namespace Parking.Simulator.Profiles;

/// <summary>
/// Each sensor reports once per <paramref name="ReportInterval"/>, over the profile's window or its
/// first <paramref name="Duration"/>. A run derives the interval from its rate
/// (<see cref="ForRate"/>; F5-6A); 3000 s is the 10 % history.
/// </summary>
internal sealed record ReportOptions(int Seed, TimeSpan ReportInterval, string SensorType = "magnetic-v1", TimeSpan? Duration = null)
{
    /// <summary>The interval at which <paramref name="slots"/> sensors send <paramref name="eventsPerSecond"/> events a second.</summary>
    public static ReportOptions ForRate(int seed, int slots, decimal eventsPerSecond)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eventsPerSecond);

        return new ReportOptions(seed, TimeSpan.FromMilliseconds((long)(slots * 1000m / eventsPerSecond)));
    }
}
