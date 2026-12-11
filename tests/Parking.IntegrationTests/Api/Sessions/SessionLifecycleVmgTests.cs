namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="SessionLifecycleScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class SessionLifecycleVmgTests(VmgApiFactory factory) : SessionLifecycleScenarios(factory), IClassFixture<VmgApiFactory>;
