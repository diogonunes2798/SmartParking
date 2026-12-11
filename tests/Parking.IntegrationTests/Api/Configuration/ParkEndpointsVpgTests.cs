using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="ParkEndpointsScenarios"/> in variant V-PG.</summary>
public sealed class ParkEndpointsVpgTests(VpgApiFactory factory) : ParkEndpointsScenarios(factory), IClassFixture<VpgApiFactory>;
