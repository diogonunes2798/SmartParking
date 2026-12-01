using Parking.Application.DomainProjection;

namespace Parking.Application.Messaging;

/// <summary>
/// The explicit set of consumers of the outbox (Q10, F3-D7): the reconciler republishes a message
/// that any of them has not recorded in the inbox, and cleans it only once all have. One entry per
/// consumer group of stream:domain; the revenue projector of F4 is added here with its group.
/// </summary>
public static class OutboxConsumers
{
    public static IReadOnlyList<string> All { get; } = [ConfigurationProjector.ConsumerName];
}
