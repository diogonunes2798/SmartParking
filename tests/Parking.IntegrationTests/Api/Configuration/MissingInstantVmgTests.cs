namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="MissingInstantScenarios"/> in variant V-MG.</summary>
[Trait("Category", "Integration")]
public sealed class MissingInstantVmgTests(VmgApiFactory factory) : MissingInstantScenarios(factory), IClassFixture<VmgApiFactory>;
