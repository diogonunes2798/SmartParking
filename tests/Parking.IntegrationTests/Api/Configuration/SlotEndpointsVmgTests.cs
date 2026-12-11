namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="SlotEndpointsScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class SlotEndpointsVmgTests(VmgApiFactory factory) : SlotEndpointsScenarios(factory), IClassFixture<VmgApiFactory>;
