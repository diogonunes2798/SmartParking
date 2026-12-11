namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="AcceptedEventScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class AcceptedEventVpgTests(VpgApiFactory factory) : AcceptedEventScenarios(factory), IClassFixture<VpgApiFactory>;
