using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Parking.Application.Diagnostics;
using Parking.Application.Projection;

namespace Parking.UnitTests.Projection;

public sealed class OccupancyProjectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProjectAsync_OneApplyFails_WaitsForTheOthersAndNeitherClearsNorAcknowledges()
    {
        var failing = Message("1-0");
        var slow = Message("2-0");
        var projection = new FakeProjection(failing.MessageId);
        var stream = new FakeStream([failing, slow]);
        var pending = new FakePendingEvents();
        using var meters = new FakeMeterFactory();
        var projector = new OccupancyProjector(
            stream, projection, pending, new ProjectionSettings(), new ConsistencyMetrics(meters), TimeProvider.System);

        var pass = projector.ProjectAsync(Ct);

        // The second message was sent without waiting for the first, and the pass does not end
        // while it is still in flight.
        Assert.Contains(slow.MessageId, projection.Requested);
        Assert.False(pass.IsCompleted);

        projection.Release();

        await Assert.ThrowsAsync<InvalidOperationException>(() => pass);
        Assert.Empty(pending.Cleared);
        Assert.Empty(stream.Acknowledged);
    }

    private static OccupancyStreamMessage Message(string id) =>
        new(id, Guid.CreateVersion7(), Guid.CreateVersion7(), "occupied", 1, 1, null);

    private sealed class FakeProjection(string failingId) : IOccupancyStateProjection
    {
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string> Requested { get; } = new();

        public void Release() => released.SetResult();

        public async Task<OccupancyApplyOutcome> ApplyAsync(OccupancyStreamMessage message, CancellationToken cancellationToken)
        {
            Requested.Enqueue(message.MessageId);
            if (message.MessageId == failingId)
            {
                throw new InvalidOperationException("Redis refused the script.");
            }

            await released.Task;
            return OccupancyApplyOutcome.Changed;
        }
    }

    private sealed class FakeStream(IReadOnlyList<OccupancyStreamMessage> messages) : IOccupancyStreamConsumer
    {
        public List<string> Acknowledged { get; } = [];

        public Task<OccupancyBatch> ReadOwnPendingAsync(int count, CancellationToken cancellationToken) => Task.FromResult(OccupancyBatch.Empty);

        public Task<OccupancyBatch> ClaimIdleAsync(int count, CancellationToken cancellationToken) => Task.FromResult(OccupancyBatch.Empty);

        public Task<OccupancyBatch> ReadNewAsync(int count, CancellationToken cancellationToken) => Task.FromResult(new OccupancyBatch(messages, []));

        public Task AcknowledgeAsync(IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken)
        {
            Acknowledged.AddRange(messageIds);
            return Task.CompletedTask;
        }
    }

    private sealed class FakePendingEvents : IPendingEvents
    {
        public List<Guid> Cleared { get; } = [];

        public Task ClearAsync(IReadOnlyCollection<Guid> eventIds, CancellationToken cancellationToken)
        {
            Cleared.AddRange(eventIds);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeMeterFactory : IMeterFactory
    {
        private readonly List<Meter> meters = [];

        public Meter Create(MeterOptions options)
        {
            var meter = new Meter(options);
            meters.Add(meter);
            return meter;
        }

        public void Dispose() => meters.ForEach(meter => meter.Dispose());
    }
}
