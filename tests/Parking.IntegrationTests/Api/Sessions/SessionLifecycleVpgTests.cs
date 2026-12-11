using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="SessionLifecycleScenarios"/> in variant V-PG.</summary>
public sealed class SessionLifecycleVpgTests(VpgApiFactory factory) : SessionLifecycleScenarios(factory), IClassFixture<VpgApiFactory>;
