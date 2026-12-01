namespace Parking.Infrastructure.Postgres.Persistence.Records;

/// <summary>A row of <c>messaging.outbox</c> (spec section 6.1), written in the command's transaction.</summary>
internal sealed class OutboxMessage
{
    public Guid Id { get; init; }

    public required string Type { get; init; }

    public required string Payload { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public DateTimeOffset? PublishedAt { get; set; }

    public int Attempts { get; set; }
}
