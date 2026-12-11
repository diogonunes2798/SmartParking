using MongoDB.Bson;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="AcceptedEventScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class AcceptedEventTests(ApiFactory factory, MongoFixture mongo) : AcceptedEventScenarios(factory), IClassFixture<ApiFactory>
{
    /// <summary>Not yet published, never given an expiry on insert, and without fields the contract does not have.</summary>
    protected override async Task AssertStoredByVariantAsync(Guid eventId, CancellationToken ct)
    {
        var stored = await IngestionApi.StoredEventAsync(mongo, eventId, ct);
        Assert.True(stored!["pending"].AsBoolean);
        Assert.False(stored.Contains("expireAt"));
        Assert.False(stored.Contains("firmwareChannel"));
        Assert.True(stored["parkId"].IsBsonBinaryData);
    }
}
