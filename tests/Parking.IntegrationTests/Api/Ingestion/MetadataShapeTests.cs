using Parking.Application.Republishing;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using Parking.Application.Ingestion;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="MetadataShapeScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class MetadataShapeTests(ApiFactory factory, MongoFixture mongo) : MetadataShapeScenarios(factory), IClassFixture<ApiFactory>
{
    /// <summary>The document keeps its field types, and the republisher sends that same document.</summary>
    protected override async Task AssertStoredByVariantAsync(Guid eventId, string metadata)
    {
        var ct = TestContext.Current.CancellationToken;
        var stored = (await IngestionApi.StoredEventAsync(mongo, eventId, ct))!["metadata"].AsBsonDocument;
        var read = (await Api.Services.GetRequiredService<IStalePendingEvents>().ListAsync(DateTimeOffset.UtcNow.AddHours(1), null, 1000, ct))
            .Single(e => e.EventId == eventId);
        Assert.Equal(stored, BsonDocument.Parse(read.MetadataJson!));
        Assert.Equal(BsonDocument.Parse(metadata), stored);
    }
}
