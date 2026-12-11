namespace Parking.IntegrationTests.Api.Availability;

/// <summary><see cref="AvailabilityScenarios"/> in variant V-PG.</summary>
[Trait("Category", "Integration")]
public sealed class AvailabilityVpgTests(VpgApiFactory factory) : MonolithicAvailabilityScenarios(factory), IClassFixture<VpgApiFactory>;
