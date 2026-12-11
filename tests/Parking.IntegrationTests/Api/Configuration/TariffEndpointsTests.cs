using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="TariffEndpointsScenarios"/> in variant H.</summary>
public sealed class TariffEndpointsTests(ApiFactory factory) : TariffEndpointsScenarios(factory), IClassFixture<ApiFactory>;
