using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="CloseAtomicityScenarios"/> in variant V-PG.</summary>
public sealed class CloseAtomicityVpgTests(VpgApiFactory factory) : CloseAtomicityScenarios(factory), IClassFixture<VpgApiFactory>;
