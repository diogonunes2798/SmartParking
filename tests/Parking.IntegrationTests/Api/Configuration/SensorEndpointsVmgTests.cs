namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="SensorEndpointsScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class SensorEndpointsVmgTests(VmgApiFactory factory) : SensorEndpointsScenarios(factory), IClassFixture<VmgApiFactory>;
