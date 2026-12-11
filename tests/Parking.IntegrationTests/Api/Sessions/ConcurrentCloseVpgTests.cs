using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="ConcurrentCloseScenarios"/> in variant V-PG.</summary>
public sealed class ConcurrentCloseVpgTests(VpgApiFactory factory) : ConcurrentCloseScenarios(factory), IClassFixture<VpgApiFactory>;
