namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="ParkEndpointsScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class ParkEndpointsVmgTests(VmgApiFactory factory) : ParkEndpointsScenarios(factory), IClassFixture<VmgApiFactory>;
