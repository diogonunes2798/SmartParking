namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="MetadataShapeScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class MetadataShapeVpgTests(VpgApiFactory factory) : MetadataShapeScenarios(factory), IClassFixture<VpgApiFactory>;
