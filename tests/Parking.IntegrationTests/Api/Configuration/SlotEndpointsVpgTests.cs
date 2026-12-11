using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="SlotEndpointsScenarios"/> in variant V-PG.</summary>
public sealed class SlotEndpointsVpgTests(VpgApiFactory factory) : SlotEndpointsScenarios(factory), IClassFixture<VpgApiFactory>;
