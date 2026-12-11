namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="MissingInstantScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class MissingInstantVpgTests(VpgApiFactory factory) : MissingInstantScenarios(factory), IClassFixture<VpgApiFactory>;
