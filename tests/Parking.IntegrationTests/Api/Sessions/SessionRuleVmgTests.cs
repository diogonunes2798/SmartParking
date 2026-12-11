namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="SessionRuleScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class SessionRuleVmgTests(VmgApiFactory factory) : SessionRuleScenarios(factory), IClassFixture<VmgApiFactory>;
