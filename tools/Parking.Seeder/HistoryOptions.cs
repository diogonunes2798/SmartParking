namespace Parking.Seeder;

/// <summary><paramref name="Days"/> whole days ending at <paramref name="End"/>, each sensor reporting once per interval.</summary>
internal sealed record HistoryOptions(int Seed, int Days, TimeSpan ReportInterval, DateTimeOffset End);
