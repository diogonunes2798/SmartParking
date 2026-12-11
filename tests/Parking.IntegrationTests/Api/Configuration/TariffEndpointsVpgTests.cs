using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="TariffEndpointsScenarios"/> in variant V-PG.</summary>
public sealed class TariffEndpointsVpgTests(VpgApiFactory factory) : TariffEndpointsScenarios(factory), IClassFixture<VpgApiFactory>;
