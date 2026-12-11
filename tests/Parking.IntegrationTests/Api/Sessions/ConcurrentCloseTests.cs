using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="ConcurrentCloseScenarios"/> in variant H.</summary>
public sealed class ConcurrentCloseTests(ApiFactory factory) : ConcurrentCloseScenarios(factory), IClassFixture<ApiFactory>;
