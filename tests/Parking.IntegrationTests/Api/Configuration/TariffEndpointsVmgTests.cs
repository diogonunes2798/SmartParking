namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="TariffEndpointsScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class TariffEndpointsVmgTests(VmgApiFactory factory) : TariffEndpointsScenarios(factory), IClassFixture<VmgApiFactory>;
