using System.Net;
using Microsoft.Extensions.Time.Testing;
using Parking.LoadTests;
using Parking.Simulator.Anomalies;

namespace Parking.UnitTests.Load;

public sealed class RunTallyTests
{
    [Fact]
    public void EventStarted_ManyEvents_KeepsWhenTheLastOneWasSent()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
        var tally = new RunTally(clock: clock);
        Assert.Null(tally.LastEventSentAt);

        tally.EventStarted();
        clock.Advance(TimeSpan.FromSeconds(90));
        tally.EventStarted();
        clock.Advance(TimeSpan.FromSeconds(30));
        // A request of the mix is not an event of the queue.
        tally.Started();

        Assert.Equal(new DateTimeOffset(2026, 12, 10, 12, 1, 30, TimeSpan.Zero), tally.LastEventSentAt);
        Assert.Equal(3, tally.Unanswered);
    }

    [Fact]
    public void Record_MixedKinds_CountsEachAgainstItsOwnKind()
    {
        var tally = new RunTally();

        tally.Started();
        tally.Record(DeliveryKind.Valid, true, null);
        tally.Started();
        tally.Record(RunTally.Availability, true, null);
        tally.Started();
        tally.Record(RunTally.SessionOpen, false, "expected 201, got 409");

        Assert.Equal(1, tally.NotAsExpected);
        Assert.Equal(0, tally.Unanswered);
        Assert.Equal(["SessionOpen: expected 201, got 409"], tally.Mismatches);
        Assert.Equal(Enum.GetNames<DeliveryKind>().Length + 2, tally.Summary().Count);
    }

    [Fact]
    public void RecordNoAnswer_RequestThatTimedOut_IsCountedAsNoAnswerAndNotAsExpected()
    {
        var tally = new RunTally();

        tally.Started();
        tally.RecordNoAnswer(nameof(DeliveryKind.Valid), "TaskCanceledException");
        tally.Started();
        tally.Record(RunTally.SessionOpen, false, "expected 201, got 409");

        Assert.Equal(1, tally.NoAnswer);
        Assert.Equal(2, tally.NotAsExpected);
        // Unanswered stays what it was in the results already recorded: still in flight at the end.
        Assert.Equal(0, tally.Unanswered);
    }

    [Fact]
    public async Task WaitForAnswersAsync_NoAnswerWithinTheLimit_ReturnsOnTheInjectedClock()
    {
        var clock = new FakeTimeProvider();
        var tally = new RunTally(clock: clock);
        tally.Started();

        var waiting = tally.WaitForAnswersAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
        Assert.False(waiting.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(15));

        await waiting.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(1, tally.Unanswered);
    }

    [Fact]
    public void Unanswered_RequestStartedAndNotRecorded_IsCounted()
    {
        var tally = new RunTally();

        tally.Started();

        Assert.Equal(1, tally.Unanswered);
    }

    [Theory]
    [InlineData(202, 200, 0)]
    [InlineData(200, 202, 0)]
    [InlineData(202, 202, 2)]
    [InlineData(200, 200, 2)]
    public void RecordAnswer_EventSentTwice_IsJudgedAsOne202AndOne200InEitherOrder(int original, int copy, long notAsExpected)
    {
        var id = Guid.NewGuid();
        var tally = new RunTally(new HashSet<Guid> { id });

        tally.Started();
        tally.Started();
        tally.RecordAnswer(new PlannedDelivery(DeliveryKind.Duplicate, "{}", HttpStatusCode.OK, id), copy);
        tally.RecordAnswer(new PlannedDelivery(DeliveryKind.Valid, "{}", HttpStatusCode.Accepted, id), original);

        Assert.Equal(notAsExpected, tally.NotAsExpected);
    }

    [Theory]
    [InlineData(202, 0)]
    [InlineData(200, 1)]
    public void RecordAnswer_CopyNeverSentBeforeTheRunEnded_JudgesTheOriginalAlone(int original, long notAsExpected)
    {
        var id = Guid.NewGuid();
        var tally = new RunTally(new HashSet<Guid> { id });

        tally.Started();
        tally.RecordAnswer(new PlannedDelivery(DeliveryKind.Valid, "{}", HttpStatusCode.Accepted, id), original);

        Assert.Equal(notAsExpected, tally.NotAsExpected);
        Assert.Equal(notAsExpected, tally.Mismatches.Count);
    }

    [Fact]
    public void RecordAnswer_EventSentOnce_MustGet202()
    {
        var tally = new RunTally(new HashSet<Guid>());

        tally.Started();
        var acceptable = tally.RecordAnswer(new PlannedDelivery(DeliveryKind.Valid, "{}", HttpStatusCode.Accepted, Guid.NewGuid()), 200);

        Assert.False(acceptable);
        Assert.Equal(1, tally.NotAsExpected);
    }
}
