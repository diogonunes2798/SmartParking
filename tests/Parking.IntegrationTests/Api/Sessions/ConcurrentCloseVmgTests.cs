namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="ConcurrentCloseScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class ConcurrentCloseVmgTests(VmgApiFactory factory) : ConcurrentCloseScenarios(factory), IClassFixture<VmgApiFactory>;
