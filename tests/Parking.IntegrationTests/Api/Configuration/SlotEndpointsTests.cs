using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="SlotEndpointsScenarios"/> in variant H.</summary>
public sealed class SlotEndpointsTests(ApiFactory factory) : SlotEndpointsScenarios(factory), IClassFixture<ApiFactory>;
