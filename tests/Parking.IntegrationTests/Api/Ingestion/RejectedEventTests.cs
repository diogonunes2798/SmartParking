namespace Parking.IntegrationTests.Api.Ingestion;

/// <summary><see cref="RejectedEventScenarios"/> in variant H.</summary>
[Trait("Category", "Integration")]
public sealed class RejectedEventTests(ApiFactory factory) : RejectedEventScenarios(factory), IClassFixture<ApiFactory>;
