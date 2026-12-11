using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="SensorEndpointsScenarios"/> in variant H.</summary>
public sealed class SensorEndpointsTests(ApiFactory factory) : SensorEndpointsScenarios(factory), IClassFixture<ApiFactory>;
