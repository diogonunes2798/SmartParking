using System.Collections.Concurrent;
using Parking.Simulator.Anomalies;

namespace Parking.LoadTests;

/// <summary>What each kind of delivery got, against what it was owed. Thread safe.</summary>
internal sealed class RunTally
{
    private const int MismatchesKept = 20;

    private readonly long[] sent = new long[Enum.GetValues<DeliveryKind>().Length];
    private readonly long[] matched = new long[Enum.GetValues<DeliveryKind>().Length];
    private readonly ConcurrentQueue<string> mismatches = new();

    private long started;
    private long finished;

    public void Started() => Interlocked.Increment(ref started);

    /// <summary>Waits for the requests still in flight when the scenario ended, as long as the client may take.</summary>
    public async Task WaitForAnswersAsync(TimeSpan limit)
    {
        var until = DateTimeOffset.UtcNow + limit;
        while (Volatile.Read(ref finished) < Volatile.Read(ref started) && DateTimeOffset.UtcNow < until)
        {
            await Task.Delay(100);
        }
    }

    public long Unanswered => Volatile.Read(ref started) - Volatile.Read(ref finished);

    public void Record(DeliveryKind kind, bool isExpected, string? detail)
    {
        Interlocked.Increment(ref finished);
        Interlocked.Increment(ref sent[(int)kind]);
        if (isExpected)
        {
            Interlocked.Increment(ref matched[(int)kind]);
        }
        else if (mismatches.Count < MismatchesKept)
        {
            mismatches.Enqueue($"{kind}: {detail}");
        }
    }

    public IReadOnlyDictionary<string, object> Summary() =>
        Enum.GetValues<DeliveryKind>().ToDictionary(
            kind => kind.ToString(),
            kind => (object)new { sent = Volatile.Read(ref sent[(int)kind]), asExpected = Volatile.Read(ref matched[(int)kind]) });

    public long NotAsExpected => sent.Sum() - matched.Sum();

    public IReadOnlyList<string> Mismatches => [.. mismatches];
}
