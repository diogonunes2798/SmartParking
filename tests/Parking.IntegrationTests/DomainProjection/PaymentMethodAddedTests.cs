using Microsoft.Extensions.DependencyInjection;
using Parking.Application.Users;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.DomainProjection;

/// <summary>
/// The message of the payment method command (spec section 7.2): both consumers record it, or the
/// reconciler would republish it for ever (Q10).
/// </summary>
[Collection(DomainProjectionDefinition.Name)]
[Trait("Category", "Integration")]
public sealed class PaymentMethodAddedTests(PostgresFixture postgres, MongoFixture mongo, RedisFixture redis, DomainDatabase database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Published_PaymentMethodAdded_IsRecordedByBothConsumers()
    {
        await using var world = await DomainWorld.CreateAsync(postgres, mongo, redis, database);
        var added = new PaymentMethodAdded(Guid.CreateVersion7(), world.Clock.GetUtcNow(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await world.EnqueueAsync(Ct, added);
        await world.PublishAsync(Ct);

        await world.DrainProjectorAsync(Ct);

        Assert.Equal([added.EventId], await world.InboxAsync("configuration", Ct));
        Assert.Equal([added.EventId], await world.InboxAsync("revenue", Ct));
        Assert.Equal("payment-methods.added", added.Type);
    }
}
