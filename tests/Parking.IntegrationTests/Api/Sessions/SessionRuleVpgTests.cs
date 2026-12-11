using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="SessionRuleScenarios"/> in variant V-PG.</summary>
public sealed class SessionRuleVpgTests(VpgApiFactory factory) : SessionRuleScenarios(factory), IClassFixture<VpgApiFactory>;
