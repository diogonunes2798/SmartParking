using Parking.Application.Messaging;
using Parking.Infrastructure.Postgres.Persistence.Monolithic;

namespace Parking.IntegrationTests.Postgres.Monolithic;

/// <summary>
/// The variants without a bus apply a domain event in the command's transaction (Q1). Every event type must
/// be dealt with explicitly, so that a new one cannot be dropped without anyone deciding it.
/// </summary>
public sealed class MonolithicOutboxTests
{
    public static TheoryData<Type> EventTypes => [.. typeof(OutboxEvent).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(OutboxEvent)))];

    [Theory]
    [MemberData(nameof(EventTypes))]
    public void Effect_EveryDomainEvent_IsHandledExplicitly(Type type) =>
        Assert.True(
            MonolithicEvents.Handles(type),
            $"{type.Name} is neither applied nor listed as having nothing to apply.");
}
