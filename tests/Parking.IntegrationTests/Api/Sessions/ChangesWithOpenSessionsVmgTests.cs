namespace Parking.IntegrationTests.Api.Sessions;

/// <summary><see cref="ChangesWithOpenSessionsScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class ChangesWithOpenSessionsVmgTests(VmgApiFactory factory) : ChangesWithOpenSessionsScenarios(factory), IClassFixture<VmgApiFactory>;
