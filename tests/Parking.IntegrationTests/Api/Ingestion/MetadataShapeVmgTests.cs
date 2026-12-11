using MongoDB.Bson;
using MongoDB.Driver;
using Parking.IntegrationTests.Fixtures;

namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="MetadataShapeScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class MetadataShapeVmgTests(VmgApiFactory factory) : MetadataShapeScenarios(factory), IClassFixture<VmgApiFactory>
{
    /// <summary>The document keeps its field types.</summary>
    protected override async Task AssertStoredByVariantAsync(Guid eventId, string metadata)
    {
        var stored = await ((VmgDatabase)Api.Database).Collection("occupancy_events")
            .Find(new BsonDocument("_id", new BsonBinaryData(eventId, GuidRepresentation.Standard)))
            .SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(BsonDocument.Parse(metadata), stored["metadata"].AsBsonDocument);
    }
}
