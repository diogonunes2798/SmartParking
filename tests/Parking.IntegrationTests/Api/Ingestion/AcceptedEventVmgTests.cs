namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="AcceptedEventScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class AcceptedEventVmgTests(VmgApiFactory factory) : AcceptedEventScenarios(factory), IClassFixture<VmgApiFactory>;
