using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="SensorEndpointsScenarios"/> in variant V-PG.</summary>
public sealed class SensorEndpointsVpgTests(VpgApiFactory factory) : SensorEndpointsScenarios(factory), IClassFixture<VpgApiFactory>;
