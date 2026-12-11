using System.Collections.Concurrent;
using Parking.Simulator.Anomalies;

namespace Parking.LoadTests;

/// <summary>
/// What each kind of request got, against what it was owed: the five kinds of sensor delivery and, in E2 and E3, the
/// availability reads and the session opens of the mix. Thread safe.
/// </summary>
internal sealed class RunTally(IReadOnlySet<Guid>? duplicated = null, TimeProvider? clock = null)
{
    public const string Availability = "Availability";
    public const string SessionOpen = "SessionOpen";

    private const int MismatchesKept = 20;

    // Every kind is there from the start, so a kind that was never sent shows as 0 of 0.
    private readonly Dictionary<string, Counter> counters = Enum.GetNames<DeliveryKind>().Append(Availability).Append(SessionOpen).ToDictionary(name => name, _ => new Counter());
    private readonly ConcurrentQueue<string> mismatches = new();

    // The two answers of an event sent twice, [original, copy]; 0 until answered. Judged together, in the totals.
    private readonly Dictionary<Guid, int[]> pairs = (duplicated ?? new HashSet<Guid>()).ToDictionary(id => id, _ => new int[2]);

    private long lastEventSent;
    private long started;
    private long finished;
    private long noAnswer;

    public void Started() => Interlocked.Increment(ref started);

    /// <summary>A sensor delivery is being sent: the last one marks the end of the load for the queue measurement (F5-QUEUE).</summary>
    public void EventStarted()
    {
        Started();
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcTicks;
        // The latest wins, whatever order the threads arrive in.
        long seen;
        while ((seen = Interlocked.Read(ref lastEventSent)) < now && Interlocked.CompareExchange(ref lastEventSent, now, seen) != seen)
        {
        }
    }

    public DateTimeOffset? LastEventSentAt => Interlocked.Read(ref lastEventSent) is var ticks and > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    /// <summary>Waits for the requests still in flight when the scenario ended, as long as the client may take.</summary>
    public async Task WaitForAnswersAsync(TimeSpan limit, CancellationToken cancellationToken = default)
    {
        var time = clock ?? TimeProvider.System;
        var until = time.GetUtcNow() + limit;
        while (Volatile.Read(ref finished) < Volatile.Read(ref started) && time.GetUtcNow() < until)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), time, cancellationToken);
        }
    }

    public long Unanswered => Volatile.Read(ref started) - Volatile.Read(ref finished);

    /// <summary>Requests that timed out or whose connection failed: lost, and counted in <see cref="NotAsExpected"/> too.</summary>
    public long NoAnswer => Volatile.Read(ref noAnswer);

    public void RecordNoAnswer(string kind, string detail)
    {
        Interlocked.Increment(ref noAnswer);
        Record(kind, false, detail);
    }

    /// <summary>
    /// Records the answer to a sensor delivery and says whether it is acceptable on its own. An event sent twice is owed one 202 and
    /// one 200 in either order (the copy can arrive first under load), so each answer of the pair only has to be one of the two and
    /// the pair is judged in the totals.
    /// </summary>
    public bool RecordAnswer(PlannedDelivery delivery, int status)
    {
        if (delivery.Kind is DeliveryKind.Valid or DeliveryKind.Duplicate && pairs.TryGetValue(delivery.EventId, out var answers))
        {
            Interlocked.Increment(ref finished);
            Interlocked.Increment(ref counters[delivery.Kind.ToString()].Sent);
            Volatile.Write(ref answers[delivery.Kind == DeliveryKind.Valid ? 0 : 1], status);
            return status is 200 or 202;
        }

        var asExpected = status == (int)delivery.Expected;
        Record(delivery.Kind, asExpected, $"expected {(int)delivery.Expected}, got {status}");
        return asExpected;
    }

    public void Record(DeliveryKind kind, bool isExpected, string? detail) => Record(kind.ToString(), isExpected, detail);

    public void Record(string kind, bool isExpected, string? detail)
    {
        Interlocked.Increment(ref finished);
        var counter = counters[kind];
        Interlocked.Increment(ref counter.Sent);
        if (isExpected)
        {
            Interlocked.Increment(ref counter.Matched);
        }
        else if (mismatches.Count < MismatchesKept)
        {
            mismatches.Enqueue($"{kind}: {detail}");
        }
    }

    public IReadOnlyDictionary<string, object> Summary()
    {
        var matchedPairs = pairs.Values.Count(IsMatched);
        var matchedAlone = pairs.Values.Count(IsMatchedAlone);
        return counters.ToDictionary(
            pair => pair.Key,
            pair => (object)new
            {
                sent = Volatile.Read(ref pair.Value.Sent),
                asExpected = Volatile.Read(ref pair.Value.Matched) + pair.Key switch
                {
                    nameof(DeliveryKind.Valid) => matchedPairs + matchedAlone,
                    nameof(DeliveryKind.Duplicate) => matchedPairs,
                    _ => 0,
                },
            });
    }

    public long NotAsExpected => counters.Values.Sum(counter => Volatile.Read(ref counter.Sent) - Volatile.Read(ref counter.Matched)) - (2L * pairs.Values.Count(IsMatched)) - pairs.Values.Count(IsMatchedAlone);

    /// <summary>The first ones: the answers that were not owed, then the pairs that were not one 202 and one 200.</summary>
    public IReadOnlyList<string> Mismatches =>
        [.. mismatches.Concat(pairs.Where(pair => !IsMatched(pair.Value) && !IsMatchedAlone(pair.Value) && pair.Value.Any(status => status != 0))
            .Select(pair => $"Pair {pair.Key}: original {pair.Value[0]}, copy {pair.Value[1]}")).Take(MismatchesKept)];

    private static bool IsMatched(int[] answers) => answers is [200, 202] or [202, 200];

    // The run can end between an event and its copy, which is then never sent. A copy sent and not answered shows in Unanswered.
    private static bool IsMatchedAlone(int[] answers) => answers is [202, 0];

    private sealed class Counter
    {
        public long Sent;
        public long Matched;
    }
}
