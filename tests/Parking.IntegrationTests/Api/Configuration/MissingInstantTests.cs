namespace Parking.IntegrationTests.Api.Configuration;

/// <summary><see cref="MissingInstantScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class MissingInstantTests(ApiFactory factory) : MissingInstantScenarios(factory), IClassFixture<ApiFactory>;
