using Parking.IntegrationTests.Api;

namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="SessionRuleScenarios"/> in variant H.</summary>
public sealed class SessionRuleTests(ApiFactory factory) : SessionRuleScenarios(factory), IClassFixture<ApiFactory>;
