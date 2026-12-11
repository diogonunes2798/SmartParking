using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="ParkEndpointsScenarios"/> in variant H.</summary>
public sealed class ParkEndpointsTests(ApiFactory factory) : ParkEndpointsScenarios(factory), IClassFixture<ApiFactory>;
