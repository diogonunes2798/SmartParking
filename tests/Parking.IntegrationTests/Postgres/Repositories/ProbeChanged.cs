using Parking.Application.Messaging;

namespace Parking.IntegrationTests.Postgres.Repositories;

/// <summary>A test-only outbox event: the mechanism is under test, not a specific contract.</summary>
internal sealed record ProbeChanged(Guid EventId, DateTimeOffset OccurredAt, Guid EntityId)
    : OutboxEvent(EventId, OccurredAt)
{
    public override string Type => "tests.probe-changed";
}
