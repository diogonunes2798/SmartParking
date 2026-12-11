namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="CloseAtomicityScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class CloseAtomicityVmgTests(VmgApiFactory factory) : CloseAtomicityScenarios(factory), IClassFixture<VmgApiFactory>;
